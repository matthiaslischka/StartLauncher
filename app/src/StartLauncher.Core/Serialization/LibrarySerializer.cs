using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using StartLauncher.Core.Model;

namespace StartLauncher.Core.Serialization;

/// <summary>
/// Reads and writes <c>startlauncher.json</c> (§6). Shortcuts are mapped manually by <c>type</c>;
/// unknown properties go to <see cref="Shortcut.ExtensionData"/> / <see cref="ShortcutLibrary.ExtensionData"/>
/// and unknown types become <see cref="UnsupportedShortcut"/>, so everything round-trips (§6.6).
/// Output: UTF-8 without BOM, indented (LF), every field written explicitly.
/// </summary>
public static class LibrarySerializer
{
    /// <summary>
    /// Migration steps for older libraries. <c>Migrations[i]</c> upgrades the root object from
    /// version <c>i + 1</c> to <c>i + 2</c>.
    /// </summary>
    private static readonly Func<JsonObject, JsonObject>[] Migrations = [MigrateV1ToV2];

    /// <summary>
    /// v1 → v2: adds the layout (§6.7). Version 1 had no manual order and the app listed shortcuts by name,
    /// so the initial layout is every shortcut, ungrouped, sorted A–Z the way the 2.1 list showed them.
    /// </summary>
    private static JsonObject MigrateV1ToV2(JsonObject root)
    {
        var entries = new List<(Guid Id, string Name)>();
        if (root["shortcuts"] is JsonArray arr)
        {
            foreach (var item in arr)
            {
                if (item is not JsonObject o) continue;
                if (o["id"] is not JsonValue idValue || !idValue.TryGetValue<string>(out var idText)
                    || !Guid.TryParse(idText, out var id) || id == Guid.Empty) continue;
                var name = o["name"] is JsonValue nv && nv.TryGetValue<string>(out var n) ? n : "";
                entries.Add((id, name));
            }
        }
        var layout = new JsonArray();
        // OrderBy is stable: names that compare equal keep their file order.
        foreach (var (id, _) in entries.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase))
            layout.Add(new JsonObject { ["shortcut"] = id.ToString("D") });
        root["layout"] = layout;
        return root;
    }

    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Indented = true,
        NewLine = "\n",
        // Keep the file human-readable: do not escape non-ASCII characters.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly string[] CommonFields = ["id", "name", "type", "enabled", "icon"];
    private static readonly Dictionary<ShortcutType, HashSet<string>> KnownFields = new()
    {
        [ShortcutType.Url] = Fields("url", "browserPath", "browserArguments"),
        [ShortcutType.Application] = Fields("path", "arguments", "workingDirectory", "windowStyle", "runAsAdmin"),
        [ShortcutType.File] = Fields("path"),
        [ShortcutType.Folder] = Fields("path"),
        [ShortcutType.Script] = Fields("shell", "powershellEdition", "content", "arguments", "workingDirectory",
            "environment", "windowStyle", "keepOpen", "runAsAdmin", "loadProfile"),
    };

    private static HashSet<string> Fields(params string[] specific) => [.. CommonFields, .. specific];

    // ---------------------------------------------------------------- reading

    /// <summary>
    /// Parses a library strictly. Any invalid known-type shortcut makes the whole file invalid,
    /// except for libraries with a newer schema, where unreadable entries are kept as
    /// <see cref="UnsupportedShortcut"/> ("parse what you can"). Older schemas are migrated in memory.
    /// </summary>
    /// <exception cref="LibraryFormatException">Invalid JSON, missing required fields or wrong types.</exception>
    public static ShortcutLibrary Deserialize(ReadOnlySpan<byte> utf8)
        => Read(utf8, errors: null);

    /// <summary>
    /// Lenient parse used for import (§9.2): invalid shortcut entries are skipped and reported in
    /// <paramref name="skipped"/> instead of failing the whole file. Root-level problems still throw.
    /// </summary>
    public static ShortcutLibrary DeserializeLenient(ReadOnlySpan<byte> utf8, out IReadOnlyList<ShortcutReadError> skipped)
    {
        var errors = new List<ShortcutReadError>();
        var lib = Read(utf8, errors);
        skipped = errors;
        return lib;
    }

    private static ShortcutLibrary Read(ReadOnlySpan<byte> utf8, List<ShortcutReadError>? errors)
    {
        if (utf8.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) utf8 = utf8[3..];
        if (utf8.IsEmpty) throw new LibraryFormatException("The library file is empty.");

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(utf8.ToArray());
        }
        catch (JsonException ex)
        {
            var where = ex.LineNumber is { } line
                ? $" (line {line + 1}, position {(ex.BytePositionInLine ?? 0) + 1})"
                : "";
            throw new LibraryFormatException($"The library is not valid JSON{where}.", ex);
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new LibraryFormatException("The library must be a JSON object.");

            if (!root.TryGetProperty("schemaVersion", out var ver))
                throw new LibraryFormatException("The library has no \"schemaVersion\".");
            if (ver.ValueKind != JsonValueKind.Number || !ver.TryGetInt32(out var version))
                throw new LibraryFormatException("\"schemaVersion\" must be an integer.");
            if (version < 1)
                throw new LibraryFormatException($"\"schemaVersion\" {version} is not supported.");

            if (version < ShortcutLibrary.CurrentSchemaVersion)
            {
                // Migrate v→v+1→… in memory (§6.6); the next save writes the current version.
                var node = JsonNode.Parse(root.GetRawText())!.AsObject();
                for (var v = version; v < ShortcutLibrary.CurrentSchemaVersion; v++)
                    node = Migrations[v - 1](node);
                node["schemaVersion"] = ShortcutLibrary.CurrentSchemaVersion;
                return Read(Encoding.UTF8.GetBytes(node.ToJsonString()), errors);
            }

            var newer = version > ShortcutLibrary.CurrentSchemaVersion;
            var lib = new ShortcutLibrary { SchemaVersion = version };

            if (!root.TryGetProperty("shortcuts", out var arr))
                throw new LibraryFormatException("The library has no \"shortcuts\" array.");
            if (arr.ValueKind != JsonValueKind.Array)
                throw new LibraryFormatException("\"shortcuts\" must be an array.");

            foreach (var prop in root.EnumerateObject())
            {
                if (prop.NameEquals("schemaVersion") || prop.NameEquals("shortcuts") || prop.NameEquals("layout")) continue;
                (lib.ExtensionData ??= new())[prop.Name] = prop.Value.Clone();
            }

            if (root.TryGetProperty("layout", out var layoutElement))
            {
                try
                {
                    lib.Layout = ReadLayout(layoutElement);
                }
                catch (LibraryFormatException) when (newer)
                {
                    // A newer app may have changed the layout's shape: show the shortcuts ungrouped.
                    lib.Layout = new();
                }
            }

            var ids = new HashSet<Guid>();
            var index = 0;
            foreach (var el in arr.EnumerateArray())
            {
                var i = index++;
                Shortcut s;
                try
                {
                    s = ReadShortcut(el, i);
                }
                catch (LibraryFormatException) when (newer && el.ValueKind == JsonValueKind.Object)
                {
                    // Newer schema: a known type may have changed shape. Keep it raw and untouched.
                    s =ReadUnsupported(el, TryGetString(el, "type") ?? "");
                }
                catch (LibraryFormatException ex) when (errors is not null)
                {
                    errors.Add(new ShortcutReadError(i, TryGetName(el), ex.Message));
                    continue;
                }

                if (s.Id != Guid.Empty && !ids.Add(s.Id))
                {
                    var msg = $"Shortcut #{i + 1} ('{s.Name}'): id {s.Id:D} appears more than once.";
                    if (errors is null) throw new LibraryFormatException(msg);
                    errors.Add(new ShortcutReadError(i, s.Name, msg));
                    continue;
                }
                lib.Shortcuts.Add(s);
            }
            lib.NormalizeLayout();
            return lib;
        }
    }

    /// <summary>
    /// Reads the layout array (§6.7): <c>{"shortcut": id}</c> or <c>{"group": id, "name": …, "shortcuts": [id, …]}</c>.
    /// Entries of an unknown shape are ignored; references to missing shortcuts are dropped by NormalizeLayout.
    /// </summary>
    private static List<LayoutNode> ReadLayout(JsonElement el)
    {
        if (el.ValueKind != JsonValueKind.Array) throw new LibraryFormatException("\"layout\" must be an array.");
        var result = new List<LayoutNode>();
        var index = 0;
        foreach (var item in el.EnumerateArray())
        {
            index++;
            if (item.ValueKind != JsonValueKind.Object)
                throw new LibraryFormatException($"Layout entry #{index} must be a JSON object.");
            if (item.TryGetProperty("shortcut", out var sid))
            {
                result.Add(new ShortcutNode(LayoutGuid(sid, $"Layout entry #{index}: \"shortcut\"")));
            }
            else if (item.TryGetProperty("group", out var gid))
            {
                var group = new GroupNode { Id = LayoutGuid(gid, $"Layout entry #{index}: \"group\"") };
                if (!item.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String)
                    throw new LibraryFormatException($"Layout entry #{index}: group \"name\" must be a string.");
                group.Name = name.GetString()!;
                if (item.TryGetProperty("shortcuts", out var members))
                {
                    if (members.ValueKind != JsonValueKind.Array)
                        throw new LibraryFormatException($"Layout entry #{index}: group \"shortcuts\" must be an array.");
                    foreach (var m in members.EnumerateArray())
                        group.ShortcutIds.Add(LayoutGuid(m, $"Layout entry #{index}: a group member"));
                }
                result.Add(group);
            }
        }
        return result;
    }

    private static Guid LayoutGuid(JsonElement el, string what)
    {
        if (el.ValueKind != JsonValueKind.String || !Guid.TryParse(el.GetString(), out var g) || g == Guid.Empty)
            throw new LibraryFormatException($"{what} must be a GUID string.");
        return g;
    }

    private static string? TryGetString(JsonElement el, string name)
        => el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String
            ? p.GetString() : null;

    private static string? TryGetName(JsonElement el) => TryGetString(el, "name");

    private static Shortcut ReadShortcut(JsonElement el, int index)
    {
        if (el.ValueKind != JsonValueKind.Object)
            throw new LibraryFormatException($"Shortcut #{index + 1} must be a JSON object.");

        var r = new FieldReader(el, index);
        var typeText = r.RequiredString("type");
        var type = ParseType(typeText);
        if (type is null) return ReadUnsupported(el, typeText);

        Shortcut s = type.Value switch
        {
            ShortcutType.Url => new UrlShortcut
            {
                Url = r.RequiredString("url"),
                BrowserPath = r.NullableString("browserPath"),
                BrowserArguments = r.String("browserArguments", ""),
            },
            ShortcutType.Application => new ApplicationShortcut
            {
                Path = r.RequiredString("path"),
                Arguments = r.String("arguments", ""),
                WorkingDirectory = r.NullableString("workingDirectory"),
                WindowStyle = r.Enum("windowStyle", WindowStyle.Normal, ParseWindowStyle),
                RunAsAdmin = r.Bool("runAsAdmin", false),
            },
            ShortcutType.File => new FileShortcut { Path = r.RequiredString("path") },
            ShortcutType.Folder => new FolderShortcut { Path = r.RequiredString("path") },
            ShortcutType.Script => ReadScript(r),
            _ => throw new InvalidOperationException(),
        };

        s.Id = r.RequiredGuid("id");
        s.Name = r.RequiredString("name");
        s.Enabled = r.Bool("enabled", true);
        s.Icon = r.Icon("icon");

        var known = KnownFields[type.Value];
        foreach (var prop in el.EnumerateObject())
        {
            if (known.Contains(prop.Name)) continue;
            (s.ExtensionData ??= new())[prop.Name] = prop.Value.Clone();
        }
        return s;
    }

    private static ScriptShortcut ReadScript(FieldReader r)
    {
        var shell = r.RequiredEnum("shell", ParseShell);
        return new ScriptShortcut
        {
            Shell = shell,
            PowerShellEdition = r.NullableEnum("powershellEdition", ParseEdition)
                                ?? (shell == ScriptShell.PowerShell ? PowerShellEdition.Auto : null),
            Content = r.RequiredString("content"),
            Arguments = r.String("arguments", ""),
            WorkingDirectory = r.NullableString("workingDirectory"),
            Environment = r.StringMap("environment"),
            WindowStyle = r.Enum("windowStyle", WindowStyle.Normal, ParseWindowStyle),
            KeepOpen = r.Bool("keepOpen", false),
            RunAsAdmin = r.Bool("runAsAdmin", false),
            LoadProfile = r.Bool("loadProfile", false),
        };
    }

    private static UnsupportedShortcut ReadUnsupported(JsonElement el, string rawType)
    {
        var s = new UnsupportedShortcut { RawType = rawType, Raw = el.Clone() };
        if (TryGetString(el, "id") is { } id && Guid.TryParse(id, out var g)) s.Id = g;
        s.Name = TryGetName(el) ?? "";
        if (el.TryGetProperty("enabled", out var en) && en.ValueKind is JsonValueKind.True or JsonValueKind.False)
            s.Enabled = en.GetBoolean();
        return s;
    }

    private sealed class FieldReader(JsonElement el, int index)
    {
        private string Context
        {
            get
            {
                var name = TryGetName(el);
                return name is null ? $"Shortcut #{index + 1}" : $"Shortcut #{index + 1} ('{name}')";
            }
        }

        private LibraryFormatException Error(string field, string problem)
            => new($"{Context}: field \"{field}\" {problem}.");

        private bool TryGet(string field, out JsonElement value) => el.TryGetProperty(field, out value);

        public string RequiredString(string field)
        {
            if (!TryGet(field, out var v)) throw Error(field, "is missing");
            if (v.ValueKind != JsonValueKind.String) throw Error(field, "must be a string");
            return v.GetString()!;
        }

        public string String(string field, string fallback)
        {
            if (!TryGet(field, out var v)) return fallback;
            if (v.ValueKind != JsonValueKind.String) throw Error(field, "must be a string");
            return v.GetString()!;
        }

        public string? NullableString(string field)
        {
            if (!TryGet(field, out var v) || v.ValueKind == JsonValueKind.Null) return null;
            if (v.ValueKind != JsonValueKind.String) throw Error(field, "must be a string or null");
            return v.GetString();
        }

        public bool Bool(string field, bool fallback)
        {
            if (!TryGet(field, out var v)) return fallback;
            if (v.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw Error(field, "must be true or false");
            return v.GetBoolean();
        }

        public Guid RequiredGuid(string field)
        {
            var text = RequiredString(field);
            if (!Guid.TryParse(text, out var g) || g == Guid.Empty) throw Error(field, $"is not a valid GUID (\"{text}\")");
            return g;
        }

        public T RequiredEnum<T>(string field, Func<string, T?> parse) where T : struct, System.Enum
        {
            var text = RequiredString(field);
            return parse(text) ?? throw Error(field, $"has an unknown value \"{text}\"");
        }

        public T Enum<T>(string field, T fallback, Func<string, T?> parse) where T : struct, System.Enum
        {
            if (!TryGet(field, out _)) return fallback;
            return RequiredEnum(field, parse);
        }

        public T? NullableEnum<T>(string field, Func<string, T?> parse) where T : struct, System.Enum
        {
            if (!TryGet(field, out var v) || v.ValueKind == JsonValueKind.Null) return null;
            return RequiredEnum(field, parse);
        }

        public IconData? Icon(string field)
        {
            if (!TryGet(field, out var v) || v.ValueKind == JsonValueKind.Null) return null;
            if (v.ValueKind != JsonValueKind.Object) throw Error(field, "must be null or an object { \"png\": \"<base64>\" }");
            if (!v.TryGetProperty("png", out var png) || png.ValueKind != JsonValueKind.String)
                throw Error(field, "must contain a \"png\" string");
            try
            {
                return new IconData(Convert.FromBase64String(png.GetString()!));
            }
            catch (FormatException)
            {
                throw Error(field, "contains invalid base64 data");
            }
        }

        public Dictionary<string, string> StringMap(string field)
        {
            var map = new Dictionary<string, string>();
            if (!TryGet(field, out var v) || v.ValueKind == JsonValueKind.Null) return map;
            if (v.ValueKind != JsonValueKind.Object) throw Error(field, "must be an object of strings");
            foreach (var p in v.EnumerateObject())
            {
                if (p.Value.ValueKind != JsonValueKind.String) throw Error(field, $"value of \"{p.Name}\" must be a string");
                map[p.Name] = p.Value.GetString()!;
            }
            return map;
        }
    }

    // ---------------------------------------------------------------- enum text

    public static string ToJson(ShortcutType t) => t switch
    {
        ShortcutType.Url => "url",
        ShortcutType.Application => "application",
        ShortcutType.File => "file",
        ShortcutType.Folder => "folder",
        ShortcutType.Script => "script",
        _ => throw new ArgumentOutOfRangeException(nameof(t)),
    };

    private static string ToJson(WindowStyle w) => w == WindowStyle.Minimized ? "minimized" : "normal";
    private static string ToJson(ScriptShell s) => s == ScriptShell.PowerShell ? "powershell" : "cmd";
    private static string ToJson(PowerShellEdition e) => e switch
    {
        PowerShellEdition.Pwsh => "pwsh",
        PowerShellEdition.Windows => "windows",
        _ => "auto",
    };

    private static ShortcutType? ParseType(string s) => s.ToLowerInvariant() switch
    {
        "url" => ShortcutType.Url,
        "application" => ShortcutType.Application,
        "file" => ShortcutType.File,
        "folder" => ShortcutType.Folder,
        "script" => ShortcutType.Script,
        _ => null,
    };

    private static WindowStyle? ParseWindowStyle(string s) => s.ToLowerInvariant() switch
    {
        "normal" => WindowStyle.Normal,
        "minimized" => WindowStyle.Minimized,
        _ => null,
    };

    private static ScriptShell? ParseShell(string s) => s.ToLowerInvariant() switch
    {
        "cmd" => ScriptShell.Cmd,
        "powershell" => ScriptShell.PowerShell,
        _ => null,
    };

    private static PowerShellEdition? ParseEdition(string s) => s.ToLowerInvariant() switch
    {
        "auto" => PowerShellEdition.Auto,
        "pwsh" => PowerShellEdition.Pwsh,
        "windows" => PowerShellEdition.Windows,
        _ => null,
    };

    // ---------------------------------------------------------------- writing

    /// <summary>
    /// Serializes the library at the current schema version.
    /// </summary>
    /// <exception cref="InvalidOperationException">The library has a newer schema (never write those, §6.6).</exception>
    public static byte[] Serialize(ShortcutLibrary library)
    {
        if (library.IsNewerThanApp)
            throw new InvalidOperationException(
                $"Refusing to write a library with schemaVersion {library.SchemaVersion}; this app writes version {ShortcutLibrary.CurrentSchemaVersion}.");

        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, WriterOptions))
        {
            w.WriteStartObject();
            w.WriteNumber("schemaVersion", ShortcutLibrary.CurrentSchemaVersion);
            w.WriteStartArray("shortcuts");
            foreach (var s in library.Shortcuts) WriteShortcut(w, s);
            w.WriteEndArray();
            WriteLayout(w, library);
            if (library.ExtensionData is { } ext)
                foreach (var (k, v) in ext)
                {
                    if (k is "schemaVersion" or "shortcuts" or "layout") continue;
                    w.WritePropertyName(k);
                    v.WriteTo(w);
                }
            w.WriteEndObject();
        }
        ms.WriteByte((byte)'\n');
        return ms.ToArray();
    }

    private static void WriteLayout(Utf8JsonWriter w, ShortcutLibrary library)
    {
        // Normalize a copy of the layout only; the caller's library is not changed.
        var view = new ShortcutLibrary { Shortcuts = library.Shortcuts, Layout = library.Layout.Select(n => n.Clone()).ToList() };
        view.NormalizeLayout();
        w.WriteStartArray("layout");
        foreach (var node in view.Layout)
        {
            w.WriteStartObject();
            switch (node)
            {
                case ShortcutNode sn:
                    w.WriteString("shortcut", sn.ShortcutId.ToString("D"));
                    break;
                case GroupNode g:
                    w.WriteString("group", g.Id.ToString("D"));
                    w.WriteString("name", g.Name);
                    w.WriteStartArray("shortcuts");
                    foreach (var id in g.ShortcutIds) w.WriteStringValue(id.ToString("D"));
                    w.WriteEndArray();
                    break;
            }
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    /// <summary>Serializes one shortcut as a JSON object (same format as inside the library).</summary>
    public static byte[] SerializeShortcut(Shortcut shortcut)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, WriterOptions)) WriteShortcut(w, shortcut);
        return ms.ToArray();
    }

    /// <summary>True if both shortcuts serialize to the same JSON (all fields, extension data included).</summary>
    public static bool ContentEquals(Shortcut a, Shortcut b)
        => SerializeShortcut(a).AsSpan().SequenceEqual(SerializeShortcut(b));

    private static void WriteShortcut(Utf8JsonWriter w, Shortcut s)
    {
        if (s is UnsupportedShortcut u)
        {
            u.Raw.WriteTo(w);
            return;
        }

        w.WriteStartObject();
        w.WriteString("id", s.Id.ToString("D"));
        w.WriteString("name", s.Name);
        w.WriteString("type", ToJson(s.Type));
        w.WriteBoolean("enabled", s.Enabled);
        if (s.Icon is null) w.WriteNull("icon");
        else
        {
            w.WriteStartObject("icon");
            w.WriteString("png", Convert.ToBase64String(s.Icon.Png));
            w.WriteEndObject();
        }

        switch (s)
        {
            case UrlShortcut x:
                w.WriteString("url", x.Url);
                WriteNullable(w, "browserPath", x.BrowserPath);
                w.WriteString("browserArguments", x.BrowserArguments ?? "");
                break;
            case ApplicationShortcut x:
                w.WriteString("path", x.Path);
                w.WriteString("arguments", x.Arguments ?? "");
                WriteNullable(w, "workingDirectory", x.WorkingDirectory);
                w.WriteString("windowStyle", ToJson(x.WindowStyle));
                w.WriteBoolean("runAsAdmin", x.RunAsAdmin);
                break;
            case FileShortcut x:
                w.WriteString("path", x.Path);
                break;
            case FolderShortcut x:
                w.WriteString("path", x.Path);
                break;
            case ScriptShortcut x:
                w.WriteString("shell", ToJson(x.Shell));
                if (x.Shell == ScriptShell.Cmd || x.PowerShellEdition is null) w.WriteNull("powershellEdition");
                else w.WriteString("powershellEdition", ToJson(x.PowerShellEdition.Value));
                w.WriteString("content", x.Content ?? "");
                w.WriteString("arguments", x.Arguments ?? "");
                WriteNullable(w, "workingDirectory", x.WorkingDirectory);
                w.WriteStartObject("environment");
                foreach (var (k, v) in x.Environment) w.WriteString(k, v);
                w.WriteEndObject();
                w.WriteString("windowStyle", ToJson(x.WindowStyle));
                w.WriteBoolean("keepOpen", x.KeepOpen);
                w.WriteBoolean("runAsAdmin", x.RunAsAdmin);
                w.WriteBoolean("loadProfile", x.Shell == ScriptShell.PowerShell && x.LoadProfile);
                break;
            default:
                throw new InvalidOperationException($"Unknown shortcut class {s.GetType().Name}.");
        }

        if (s.ExtensionData is { } ext)
        {
            var known = KnownFields[s.Type];
            foreach (var (k, v) in ext)
            {
                if (known.Contains(k)) continue;
                w.WritePropertyName(k);
                v.WriteTo(w);
            }
        }
        w.WriteEndObject();
    }

    private static void WriteNullable(Utf8JsonWriter w, string name, string? value)
    {
        if (value is null) w.WriteNull(name);
        else w.WriteString(name, value);
    }
}

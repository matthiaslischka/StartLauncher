using System.Text;
using System.Text.Json;
using StartLauncher.Core.Model;
using StartLauncher.Core.Serialization;

namespace StartLauncher.Core.Tests;

public class LibrarySerializerTests
{
    private const string SpecSample = """
        {
          "schemaVersion": 1,
          "shortcuts": [
            { "id": "6f1c2a0e-4b7d-4a52-9d4e-0c1f9a7b3e21", "name": "Taskboard", "type": "url", "enabled": true, "icon": null,
              "url": "https://example.com/board", "browserPath": null, "browserArguments": "" },
            { "id": "b2d0a0e0-4b7d-4a52-9d4e-0c1f9a7b3e21", "name": "Code Repo", "type": "application", "enabled": true,
              "icon": { "png": "iVBORw0KGgo=" },
              "path": "%LOCALAPPDATA%\\Programs\\Microsoft VS Code\\Code.exe", "arguments": "\"%USERPROFILE%\\src\\repo\"",
              "workingDirectory": "%USERPROFILE%\\src\\repo", "windowStyle": "normal", "runAsAdmin": false },
            { "id": "c3e1a0e0-4b7d-4a52-9d4e-0c1f9a7b3e21", "name": "Budget", "type": "file", "enabled": true, "icon": null,
              "path": "%USERPROFILE%\\Documents\\budget.xlsx" },
            { "id": "d4f2a0e0-4b7d-4a52-9d4e-0c1f9a7b3e21", "name": "Downloads", "type": "folder", "enabled": false, "icon": null,
              "path": "%USERPROFILE%\\Downloads" },
            { "id": "e5a3a0e0-4b7d-4a52-9d4e-0c1f9a7b3e21", "name": "pull repo", "type": "script", "enabled": true, "icon": null,
              "shell": "cmd", "powershellEdition": null, "content": "git pull\r\ngit status", "arguments": "",
              "workingDirectory": "%USERPROFILE%\\src\\repo", "environment": { "GIT_TERMINAL_PROMPT": "0" },
              "windowStyle": "minimized", "keepOpen": true, "runAsAdmin": false, "loadProfile": false }
          ]
        }
        """;

    private static ShortcutLibrary Parse(string json) => LibrarySerializer.Deserialize(Encoding.UTF8.GetBytes(json));

    [Fact]
    public void Reads_all_types_from_spec_sample()
    {
        var lib = Parse(SpecSample);
        Assert.Equal(2, lib.SchemaVersion); // migrated from v1 in memory
        Assert.Equal(5, lib.Shortcuts.Count);

        var url = Assert.IsType<UrlShortcut>(lib.Shortcuts[0]);
        Assert.Equal(Guid.Parse("6f1c2a0e-4b7d-4a52-9d4e-0c1f9a7b3e21"), url.Id);
        Assert.Equal("https://example.com/board", url.Url);
        Assert.Null(url.BrowserPath);

        var app = Assert.IsType<ApplicationShortcut>(lib.Shortcuts[1]);
        Assert.NotNull(app.Icon);
        Assert.Equal(Convert.FromBase64String("iVBORw0KGgo="), app.Icon!.Png);
        Assert.Equal("\"%USERPROFILE%\\src\\repo\"", app.Arguments);

        Assert.IsType<FileShortcut>(lib.Shortcuts[2]);
        Assert.False(Assert.IsType<FolderShortcut>(lib.Shortcuts[3]).Enabled);

        var script = Assert.IsType<ScriptShortcut>(lib.Shortcuts[4]);
        Assert.Equal(ScriptShell.Cmd, script.Shell);
        Assert.Null(script.PowerShellEdition);
        Assert.Equal("git pull\r\ngit status", script.Content);
        Assert.Equal("0", script.Environment["GIT_TERMINAL_PROMPT"]);
        Assert.Equal(WindowStyle.Minimized, script.WindowStyle);
        Assert.True(script.KeepOpen);
    }

    [Fact]
    public void Round_trip_is_stable_and_writes_all_fields()
    {
        var bytes1 = LibrarySerializer.Serialize(Parse(SpecSample));
        var bytes2 = LibrarySerializer.Serialize(LibrarySerializer.Deserialize(bytes1));
        Assert.Equal(bytes1, bytes2);

        var text = Encoding.UTF8.GetString(bytes1);
        Assert.Contains("\"browserPath\": null", text);
        Assert.Contains("\"powershellEdition\": null", text);
        Assert.Contains("\"icon\": null", text);
        Assert.Contains("\"windowStyle\": \"minimized\"", text);
        Assert.Contains("\"icon\": {", text);
        Assert.Contains("\"png\": \"iVBORw0KGgo=\"", text);
        Assert.Contains("\n  \"shortcuts\": [", text); // indented
    }

    [Fact]
    public void Output_is_utf8_without_bom_and_keeps_unicode_readable()
    {
        var lib = new ShortcutLibrary { Shortcuts = [Make.Url("Grüße ☃", "https://example.com/ä")] };
        var bytes = LibrarySerializer.Serialize(lib);
        Assert.False(bytes is [0xEF, 0xBB, 0xBF, ..]);
        Assert.Contains("Grüße ☃", Encoding.UTF8.GetString(bytes));
    }

    [Fact]
    public void Ids_are_lowercase_D_format_and_enums_lowercase()
    {
        var s = Make.Script("x");
        s.Shell = ScriptShell.PowerShell;
        s.PowerShellEdition = PowerShellEdition.Pwsh;
        var text = Encoding.UTF8.GetString(LibrarySerializer.Serialize(new ShortcutLibrary { Shortcuts = [s] }));
        Assert.Contains($"\"id\": \"{s.Id.ToString("D").ToLowerInvariant()}\"", text);
        Assert.Contains("\"type\": \"script\"", text);
        Assert.Contains("\"shell\": \"powershell\"", text);
        Assert.Contains("\"powershellEdition\": \"pwsh\"", text);
    }

    [Fact]
    public void Unknown_properties_round_trip_on_root_and_shortcuts()
    {
        var json = """
            { "schemaVersion": 1, "futureRoot": { "a": [1, 2] },
              "shortcuts": [ { "id": "6f1c2a0e-4b7d-4a52-9d4e-0c1f9a7b3e21", "name": "T", "type": "url", "enabled": true,
                               "icon": null, "url": "https://x/", "browserPath": null, "browserArguments": "",
                               "color": "red", "tags": ["a", "b"] } ] }
            """;
        var lib = Parse(json);
        Assert.True(lib.ExtensionData!.ContainsKey("futureRoot"));
        Assert.Equal("red", lib.Shortcuts[0].ExtensionData!["color"].GetString());

        var again = LibrarySerializer.Deserialize(LibrarySerializer.Serialize(lib));
        Assert.Equal("[1,2]", again.ExtensionData!["futureRoot"].GetProperty("a").GetRawText().Replace(" ", "").Replace("\n", ""));
        Assert.Equal(2, again.Shortcuts[0].ExtensionData!["tags"].GetArrayLength());
    }

    [Fact]
    public void Unknown_type_is_kept_raw_and_written_back_equivalently()
    {
        var raw = """{ "id": "6f1c2a0e-4b7d-4a52-9d4e-0c1f9a7b3e21", "name": "Flow", "type": "workflow", "enabled": true, "steps": [ { "x": 1.50 } ], "nested": { "deep": null } }""";
        var lib = Parse($$"""{ "schemaVersion": 1, "shortcuts": [ {{raw}} ] }""");
        var u = Assert.IsType<UnsupportedShortcut>(lib.Shortcuts[0]);
        Assert.Equal("workflow", u.RawType);
        Assert.Equal("Flow", u.Name);
        Assert.Equal(Guid.Parse("6f1c2a0e-4b7d-4a52-9d4e-0c1f9a7b3e21"), u.Id);

        var written = LibrarySerializer.Serialize(lib);
        using var doc = JsonDocument.Parse(written);
        var back = doc.RootElement.GetProperty("shortcuts")[0];
        Assert.Equal(Minify(raw), Minify(back.GetRawText()));
    }

    private static string Minify(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return JsonSerializer.Serialize(doc.RootElement);
    }

    [Fact]
    public void Newer_schema_parses_known_types_keeps_version_and_cannot_be_written()
    {
        var json = """
            { "schemaVersion": 3, "shortcuts": [
              { "id": "6f1c2a0e-4b7d-4a52-9d4e-0c1f9a7b3e21", "name": "T", "type": "url", "enabled": true, "icon": null,
                "url": "https://x/", "browserPath": null, "browserArguments": "", "newField": 1 },
              { "id": "7f1c2a0e-4b7d-4a52-9d4e-0c1f9a7b3e21", "name": "Changed", "type": "folder", "enabled": true, "icon": null,
                "path": { "v2": "structured" } },
              { "id": "8f1c2a0e-4b7d-4a52-9d4e-0c1f9a7b3e21", "name": "B", "type": "bash", "enabled": true } ] }
            """;
        var lib = Parse(json);
        Assert.Equal(3, lib.SchemaVersion);
        Assert.True(lib.IsNewerThanApp);
        Assert.IsType<UrlShortcut>(lib.Shortcuts[0]);
        Assert.IsType<UnsupportedShortcut>(lib.Shortcuts[1]); // known type, but shape changed: kept raw
        Assert.IsType<UnsupportedShortcut>(lib.Shortcuts[2]);
        Assert.Throws<InvalidOperationException>(() => LibrarySerializer.Serialize(lib));
    }

    [Theory]
    [InlineData("not json", "not valid JSON")]
    [InlineData("[]", "must be a JSON object")]
    [InlineData("""{ "shortcuts": [] }""", "schemaVersion")]
    [InlineData("""{ "schemaVersion": "1", "shortcuts": [] }""", "integer")]
    [InlineData("""{ "schemaVersion": 0, "shortcuts": [] }""", "not supported")]
    [InlineData("""{ "schemaVersion": 1 }""", "shortcuts")]
    [InlineData("""{ "schemaVersion": 1, "shortcuts": {} }""", "array")]
    [InlineData("""{ "schemaVersion": 1, "shortcuts": [ { "name": "A", "type": "url", "url": "https://x" } ] }""", "\"id\" is missing")]
    [InlineData("""{ "schemaVersion": 1, "shortcuts": [ { "id": "nope", "name": "A", "type": "url", "url": "https://x" } ] }""", "GUID")]
    [InlineData("""{ "schemaVersion": 1, "shortcuts": [ { "id": "6f1c2a0e-4b7d-4a52-9d4e-0c1f9a7b3e21", "name": "A", "type": "url" } ] }""", "\"url\" is missing")]
    [InlineData("""{ "schemaVersion": 1, "shortcuts": [ { "id": "6f1c2a0e-4b7d-4a52-9d4e-0c1f9a7b3e21", "name": "A", "type": "url", "url": "https://x", "enabled": "yes" } ] }""", "true or false")]
    [InlineData("""{ "schemaVersion": 1, "shortcuts": [ { "id": "6f1c2a0e-4b7d-4a52-9d4e-0c1f9a7b3e21", "name": 5, "type": "url", "url": "https://x" } ] }""", "\"name\" must be a string")]
    [InlineData("""{ "schemaVersion": 1, "shortcuts": [ { "id": "6f1c2a0e-4b7d-4a52-9d4e-0c1f9a7b3e21", "name": "A", "type": "script", "shell": "bash", "content": "" } ] }""", "unknown value \"bash\"")]
    [InlineData("""{ "schemaVersion": 1, "shortcuts": [ { "id": "6f1c2a0e-4b7d-4a52-9d4e-0c1f9a7b3e21", "name": "A", "type": "url", "url": "https://x", "icon": { "png": "%%%" } } ] }""", "base64")]
    public void Invalid_input_throws_helpful_LibraryFormatException(string json, string expectedFragment)
    {
        var ex = Assert.Throws<LibraryFormatException>(() => Parse(json));
        Assert.Contains(expectedFragment, ex.Message);
    }

    [Fact]
    public void Duplicate_ids_are_invalid()
    {
        var a = Make.Url("A");
        var b = Make.Url("B");
        b.Id = a.Id;
        var bytes = LibrarySerializer.Serialize(new ShortcutLibrary { Shortcuts = [a, b] });
        Assert.Throws<LibraryFormatException>(() => LibrarySerializer.Deserialize(bytes));
    }

    [Fact]
    public void Lenient_read_skips_invalid_entries()
    {
        var json = """
            { "schemaVersion": 1, "shortcuts": [
              { "id": "6f1c2a0e-4b7d-4a52-9d4e-0c1f9a7b3e21", "name": "Good", "type": "url", "url": "https://x" },
              { "id": "7f1c2a0e-4b7d-4a52-9d4e-0c1f9a7b3e21", "name": "Bad", "type": "folder" } ] }
            """;
        var lib = LibrarySerializer.DeserializeLenient(Encoding.UTF8.GetBytes(json), out var skipped);
        Assert.Single(lib.Shortcuts);
        var err = Assert.Single(skipped);
        Assert.Equal("Bad", err.Name);
        Assert.Equal(1, err.Index);
    }

    [Fact]
    public void Leading_bom_is_accepted()
    {
        var bytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("""{ "schemaVersion": 1, "shortcuts": [] }""")).ToArray();
        Assert.Empty(LibrarySerializer.Deserialize(bytes).Shortcuts);
    }

    [Fact]
    public void ContentEquals_detects_changes()
    {
        var a = Make.Url("A");
        var b = a.Clone();
        Assert.True(LibrarySerializer.ContentEquals(a, b));
        ((UrlShortcut)b).Url = "https://other/";
        Assert.False(LibrarySerializer.ContentEquals(a, b));
    }
}

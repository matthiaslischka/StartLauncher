using System.Text;
using System.Text.RegularExpressions;

namespace StartLauncher.Core.Generation;

/// <summary>
/// Builds the exact bytes of generated script files (§7.7). Pure, deterministic.
/// The user's content is written verbatim; only its line endings are normalized to CRLF.
/// Header lines are escaped for their shell; content is never escaped or expanded.
/// </summary>
public static partial class ScriptFileWriter
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];

    /// <summary>
    /// <c>scripts\&lt;id&gt;.cmd</c>: UTF-8 without BOM, CRLF.
    /// <code>
    /// @echo off
    /// chcp 65001 >nul
    /// cd /d "&lt;workingDirectory&gt;"      (only if set)
    /// set "KEY=VALUE"                 (% escaped as %%)
    /// &lt;content&gt;
    /// </code>
    /// </summary>
    /// <param name="expandedWorkingDirectory">Already env-expanded working directory, or null/empty for none.</param>
    public static byte[] BuildCmd(string content, string? expandedWorkingDirectory, IEnumerable<KeyValuePair<string, string>> environment)
    {
        var sb = new StringBuilder();
        sb.Append("@echo off\r\n");
        sb.Append("chcp 65001 >nul\r\n");
        if (!string.IsNullOrWhiteSpace(expandedWorkingDirectory))
            sb.Append("cd /d \"").Append(EscapeCmdPercent(expandedWorkingDirectory)).Append("\"\r\n");
        foreach (var (key, value) in environment)
            sb.Append("set \"").Append(EscapeCmdPercent(key)).Append('=').Append(EscapeCmdPercent(value ?? "")).Append("\"\r\n");
        sb.Append(NormalizeLineEndings(content));
        return Utf8NoBom.GetBytes(sb.ToString());
    }

    /// <summary>
    /// <c>scripts\&lt;id&gt;.ps1</c>: UTF-8 with BOM, CRLF.
    /// <code>
    /// Set-Location -LiteralPath '&lt;workingDirectory&gt;'   (only if set)
    /// $env:KEY = 'VALUE'                             (' doubled)
    /// &lt;content&gt;
    /// </code>
    /// Keys that are not plain identifiers use <c>${env:KEY}</c> syntax.
    /// </summary>
    public static byte[] BuildPowerShell(string content, string? expandedWorkingDirectory, IEnumerable<KeyValuePair<string, string>> environment)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(expandedWorkingDirectory))
            sb.Append("Set-Location -LiteralPath ").Append(PsQuote(expandedWorkingDirectory)).Append("\r\n");
        foreach (var (key, value) in environment)
        {
            if (SimpleIdentifier().IsMatch(key))
                sb.Append("$env:").Append(key);
            else
                sb.Append("${env:").Append(EscapePsBraced(key)).Append('}');
            sb.Append(" = ").Append(PsQuote(value ?? "")).Append("\r\n");
        }
        sb.Append(NormalizeLineEndings(content));
        var body = Utf8NoBom.GetBytes(sb.ToString());
        var result = new byte[Utf8Bom.Length + body.Length];
        Utf8Bom.CopyTo(result, 0);
        body.CopyTo(result, Utf8Bom.Length);
        return result;
    }

    /// <summary>Converts CRLF, lone CR and lone LF to CRLF.</summary>
    public static string NormalizeLineEndings(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        return text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n");
    }

    private static string EscapeCmdPercent(string s) => s.Replace("%", "%%");

    private static string PsQuote(string s) => "'" + s.Replace("'", "''") + "'";

    // Inside ${...} braces, '}' and '`' must be escaped with a backtick.
    private static string EscapePsBraced(string s) => s.Replace("`", "``").Replace("}", "`}").Replace("{", "`{");

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex SimpleIdentifier();
}

using StartLauncher.Core.Library;
using StartLauncher.Core.Model;
using StartLauncher.Core.Templates;
using StartLauncher.Core.Validation;

namespace StartLauncher.Core.Tests;

public sealed class ScriptTemplatesTests
{
    public static TheoryData<string> Ids()
    {
        var data = new TheoryData<string>();
        foreach (var t in ScriptTemplates.All) data.Add(t.Id);
        return data;
    }

    private static ScriptTemplate Get(string id) => ScriptTemplates.All.Single(t => t.Id == id);

    [Fact]
    public void Ids_are_unique_and_catalog_is_not_empty()
    {
        Assert.NotEmpty(ScriptTemplates.All);
        Assert.Equal(ScriptTemplates.All.Count, ScriptTemplates.All.Select(t => t.Id).Distinct().Count());
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void Applied_template_is_a_valid_shortcut(string id)
    {
        var t = Get(id);
        var s = ShortcutFactory.CreateScript(t.Shell);
        t.ApplyTo(s);
        s.Name = t.SuggestedName;

        var result = ShortcutValidator.Validate(s, Array.Empty<Shortcut>());

        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Empty(result.Warnings);
        Assert.Equal(t.Shell == ScriptShell.PowerShell ? PowerShellEdition.Auto : null, s.PowerShellEdition);
        Assert.False(s.LoadProfile);
        Assert.DoesNotContain("\n", s.Content.Replace("\r\n", "")); // CRLF only, like text typed in the editor
        Assert.False(string.IsNullOrWhiteSpace(t.Description));
    }

    [Fact]
    public void Apply_keeps_identity_and_replaces_script_settings()
    {
        var s = ShortcutFactory.CreateScript(ScriptShell.PowerShell, "mine");
        s.Environment["OLD"] = "x";
        s.Arguments = "--old";
        s.LoadProfile = true;
        var id = s.Id;

        Get("git-update-open-vscode").ApplyTo(s);

        Assert.Equal(id, s.Id);
        Assert.Equal("mine", s.Name);
        Assert.Equal(ScriptShell.Cmd, s.Shell);
        Assert.Null(s.PowerShellEdition);
        Assert.Equal("", s.Arguments);
        Assert.False(s.LoadProfile);
        Assert.Equal(new Dictionary<string, string> { ["BRANCH"] = "master" }, s.Environment);
    }
}

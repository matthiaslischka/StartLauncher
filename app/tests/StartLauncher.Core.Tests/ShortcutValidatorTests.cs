using StartLauncher.Core.Model;
using StartLauncher.Core.Validation;

namespace StartLauncher.Core.Tests;

public class ShortcutValidatorTests
{
    private static ValidationResult Name(string name, params Shortcut[] library)
        => ShortcutValidator.ValidateName(name, Guid.NewGuid(), library);

    [Theory]
    [InlineData("Taskboard")]
    [InlineData("  padded  ")]
    [InlineData("Grüße ☃ 日本")]
    [InlineData("CONSOLE")]
    [InlineData("a.b")]
    [InlineData("COM10")]
    public void Valid_names(string name) => Assert.True(Name(name).IsValid);

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a\\b")]
    [InlineData("a/b")]
    [InlineData("a:b")]
    [InlineData("a*b")]
    [InlineData("a?b")]
    [InlineData("a\"b")]
    [InlineData("a<b")]
    [InlineData("a>b")]
    [InlineData("a|b")]
    [InlineData("a\tb")]
    [InlineData("a\u0001b")]
    [InlineData("ends with dot.")]
    [InlineData("CON")]
    [InlineData("con")]
    [InlineData("PRN.txt")]
    [InlineData("aux.tar.gz")]
    [InlineData("NUL")]
    [InlineData("COM1")]
    [InlineData("com9.log")]
    [InlineData("LPT1")]
    [InlineData("LPT9.x")]
    [InlineData("STARTLAUNCHER")]
    [InlineData("startlauncher")]
    public void Invalid_names(string name)
    {
        var r = Name(name);
        Assert.False(r.IsValid);
        Assert.All(r.Errors, e => Assert.Equal(ShortcutFields.Name, e.Field));
    }

    [Fact]
    public void Length_limit_is_64_after_trim()
    {
        Assert.True(Name(new string('a', 64)).IsValid);
        Assert.True(Name("  " + new string('a', 64) + "  ").IsValid);
        Assert.False(Name(new string('a', 65)).IsValid);
    }

    [Fact]
    public void Trailing_space_is_trimmed_not_an_error()
        => Assert.Equal("abc", ShortcutValidator.NormalizeName("abc  "));

    [Fact]
    public void Duplicate_name_case_insensitive_is_an_error()
    {
        var existing = Make.Url("Taskboard");
        var r = Name("TASKBOARD", existing);
        Assert.False(r.IsValid);
        Assert.Contains("already exists", r.Errors[0].Message);
    }

    [Fact]
    public void Duplicate_detection_includes_disabled_shortcuts()
    {
        var existing = Make.Url("Taskboard");
        existing.Enabled = false;
        Assert.False(Name("taskboard", existing).IsValid);
    }

    [Fact]
    public void Duplicate_detection_uses_NFC()
    {
        var existing = Make.Url("Caf\u00E9");           // precomposed é
        Assert.False(Name("Cafe\u0301", existing).IsValid); // e + combining acute
    }

    [Fact]
    public void Own_name_is_not_a_conflict()
    {
        var s = Make.Url("Taskboard");
        Assert.True(ShortcutValidator.Validate(s, [s]).IsValid);
    }

    [Theory]
    [InlineData("Code", "Visual Studio Code", false)]
    [InlineData("Code", "Code", true)]
    [InlineData("code", "Code Insiders", true)]
    [InlineData("Notepad++ files", "notepad", true)]
    [InlineData("Taskboard", "Task Manager", false)]
    public void External_conflict_warning(string name, string startEntry, bool expectWarning)
    {
        var r = ShortcutValidator.ValidateName(name, Guid.NewGuid(), [], [startEntry]);
        Assert.True(r.IsValid);
        if (expectWarning)
            Assert.Equal(ShortcutValidator.ExternalConflictWarning, Assert.Single(r.Warnings).Message);
        else
            Assert.Empty(r.Warnings);
        Assert.Equal("Windows Search may pick another result.", ShortcutValidator.ExternalConflictWarning);
    }

    [Theory]
    [InlineData("https://example.com", true)]
    [InlineData("mailto:me@example.com", true)]
    [InlineData("vscode://file/c:/x", true)]
    [InlineData("example.com", false)]
    [InlineData("", false)]
    public void Url_must_be_absolute(string url, bool valid)
    {
        var s = Make.Url("U", url);
        var r = ShortcutValidator.Validate(s, []);
        Assert.Equal(valid, r.IsValid);
        if (!valid) Assert.Equal(ShortcutFields.Url, r.Errors[0].Field);
    }

    [Fact]
    public void Path_fields_must_be_non_empty_but_need_not_exist()
    {
        Assert.False(ShortcutValidator.Validate(new FileShortcut { Id = Guid.NewGuid(), Name = "F", Path = " " }, []).IsValid);
        Assert.False(ShortcutValidator.Validate(new FolderShortcut { Id = Guid.NewGuid(), Name = "F", Path = "" }, []).IsValid);
        Assert.False(ShortcutValidator.Validate(new ApplicationShortcut { Id = Guid.NewGuid(), Name = "F", Path = "" }, []).IsValid);
        Assert.True(ShortcutValidator.Validate(new FileShortcut { Id = Guid.NewGuid(), Name = "F", Path = @"Z:\does\not\exist.txt" }, []).IsValid);
    }

    [Fact]
    public void Empty_script_is_only_a_warning()
    {
        var r = ShortcutValidator.Validate(Make.Script("S", ""), []);
        Assert.True(r.IsValid);
        Assert.Equal(ShortcutFields.Content, Assert.Single(r.Warnings).Field);
    }

    [Fact]
    public void Environment_keys_rules()
    {
        var s = Make.Script("S");
        s.Environment = new() { [""] = "x", ["A=B"] = "y", ["ok"] = "z" };
        var r = ShortcutValidator.Validate(s, []);
        Assert.Equal(2, r.ErrorsFor(ShortcutFields.Environment).Count());

        Assert.Single(ShortcutValidator.ValidateEnvironmentKeys(["Path", "PATH"]));
        Assert.Empty(ShortcutValidator.ValidateEnvironmentKeys(["A", "B"]));
    }
}

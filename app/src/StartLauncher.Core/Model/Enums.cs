namespace StartLauncher.Core.Model;

/// <summary>Discriminator values as written in JSON ("url", "application", ...).</summary>
public enum ShortcutType { Url, Application, File, Folder, Script, Unsupported }

/// <summary>JSON: "normal" | "minimized".</summary>
public enum WindowStyle { Normal, Minimized }

/// <summary>JSON: "cmd" | "powershell".</summary>
public enum ScriptShell { Cmd, PowerShell }

/// <summary>JSON: "auto" | "pwsh" | "windows". Null in JSON when shell = cmd.</summary>
public enum PowerShellEdition { Auto, Pwsh, Windows }

using Microsoft.Win32;
using ZedCopy.Models;

namespace ZedCopy.Services;

public static class ContextMenuService
{
    private static readonly (string KeyPath, string Label)[] PasteContextKeys =
    [
        (@"Software\Classes\Directory\Background\shell\ZedCopyPaste", "Paste here with ZedCopy"),
        (@"Software\Classes\Directory\shell\ZedCopyPaste", "Paste into folder with ZedCopy"),
        (@"Software\Classes\Drive\shell\ZedCopyPaste", "Paste into drive with ZedCopy"),
    ];

    private static readonly (string KeyPath, string Label)[] DeleteContextKeys =
    [
        (@"Software\Classes\*\shell\ZedCopyDelete", "Delete with ZedCopy"),
        (@"Software\Classes\Directory\shell\ZedCopyDelete", "Delete with ZedCopy"),
    ];

    private static string? ExtractCommandExe(string? cmdVal)
    {
        if (string.IsNullOrWhiteSpace(cmdVal))
            return null;

        var trimmed = cmdVal.Trim();
        if (trimmed.StartsWith('"'))
        {
            var end = trimmed.IndexOf('"', 1);
            return end > 1 ? trimmed[1..end] : null;
        }

        var parts = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 0 ? parts[0] : null;
    }

    public static ContextMenuStatus GetStatus()
    {
        var currentExe = Environment.ProcessPath ?? string.Empty;

        string? pasteCmd = null;
        string? deleteCmd = null;

        try
        {
            using var pasteKey = Registry.CurrentUser.OpenSubKey(PasteContextKeys[0].KeyPath + @"\command");
            pasteCmd = pasteKey?.GetValue(string.Empty) as string;

            using var deleteKey = Registry.CurrentUser.OpenSubKey(DeleteContextKeys[0].KeyPath + @"\command");
            deleteCmd = deleteKey?.GetValue(string.Empty) as string;
        }
        catch
        {
            // Ignore registry read failures
        }

        var pasteEnabled = !string.IsNullOrEmpty(pasteCmd);
        var deleteEnabled = !string.IsNullOrEmpty(deleteCmd);
        var registeredExe = ExtractCommandExe(pasteCmd ?? deleteCmd);

        var pathMismatch = !string.IsNullOrEmpty(registeredExe)
            && !string.IsNullOrEmpty(currentExe)
            && !string.Equals(registeredExe, currentExe, StringComparison.OrdinalIgnoreCase);

        return new ContextMenuStatus
        {
            PasteEnabled = pasteEnabled,
            DeleteEnabled = deleteEnabled,
            RegisteredExe = registeredExe,
            CurrentExe = currentExe,
            PathMismatch = pathMismatch
        };
    }

    public static ContextMenuStatus Apply(bool pasteEnabled, bool deleteEnabled)
    {
        var currentExe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(currentExe))
            throw new InvalidOperationException("Failed to locate current executable.");

        var iconVal = $"{currentExe},0";

        foreach (var (keyPath, label) in PasteContextKeys)
        {
            if (pasteEnabled)
            {
                using var key = Registry.CurrentUser.CreateSubKey(keyPath)
                    ?? throw new InvalidOperationException($"Failed to create registry key: {keyPath}");
                key.SetValue(string.Empty, label);
                key.SetValue("Icon", iconVal);
                using var cmdKey = key.CreateSubKey("command")
                    ?? throw new InvalidOperationException($"Failed to create command subkey: {keyPath}");
                cmdKey.SetValue(string.Empty, $"\"{currentExe}\" --paste \"%V\"");
            }
            else
            {
                Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
            }
        }

        foreach (var (keyPath, label) in DeleteContextKeys)
        {
            if (deleteEnabled)
            {
                using var key = Registry.CurrentUser.CreateSubKey(keyPath)
                    ?? throw new InvalidOperationException($"Failed to create registry key: {keyPath}");
                key.SetValue(string.Empty, label);
                key.SetValue("Icon", iconVal);
                using var cmdKey = key.CreateSubKey("command")
                    ?? throw new InvalidOperationException($"Failed to create command subkey: {keyPath}");
                cmdKey.SetValue(string.Empty, $"\"{currentExe}\" --delete \"%1\"");
            }
            else
            {
                Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
            }
        }

        return GetStatus();
    }
}

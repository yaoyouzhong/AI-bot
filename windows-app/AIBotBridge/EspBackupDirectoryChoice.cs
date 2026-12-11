using System.Text.Json;

namespace AIBotBridge;

// This preference is local-only, outside BridgeSettings/configuration exports.
// No directory picker or filesystem validation runs when backup is unchecked.
internal static class EspBackupDirectoryChoice
{
    private const string Preference = "esp-backup-directory.json";

    internal static (bool Proceed, string? Directory) Select(bool required,
        Func<string> current, Func<string, string?> picker, Func<string, string> validate, Action<string> remember)
    {
        if (!required) return (true, null);
        string? picked = picker(current());
        if (picked is null) return (false, null);
        string accepted = validate(picked);
        remember(accepted);
        return (true, accepted);
    }

    internal static string CurrentDirectory()
    {
        try {
            var saved = UserPreferenceFile.Read<string>(Preference);
            if (saved is not null) return FirmwareFlasher.NormalizeLocalBackupDirectory(saved);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or JsonException or NotSupportedException or System.Security.SecurityException) { }
        return FirmwareFlasher.BackupDirectory;
    }

    internal static (bool Proceed, string? Directory) Select(IWin32Window owner, bool required)
        => SelectWithPicker(required, initial => {
            // The original default directory may not exist yet; preparing an
            // empty folder lets the first picker open on that location.
            if (string.Equals(initial, FirmwareFlasher.BackupDirectory, StringComparison.OrdinalIgnoreCase))
                try { Directory.CreateDirectory(FirmwareFlasher.NormalizeLocalBackupDirectory(initial)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException) { }
            using var dialog = new FolderBrowserDialog {
                Description = UiText.Get("flash.backup_directory_title"),
                UseDescriptionForTitle = true,
                ShowNewFolderButton = true,
                SelectedPath = initial
            };
            return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.SelectedPath : null;
        });

    internal static (bool Proceed, string? Directory) SelectWithPicker(bool required, Func<string, string?> picker)
    {
        try {
            return Select(required, CurrentDirectory, picker, ValidateWritableDirectory, directory => UserPreferenceFile.Write(Preference, directory));
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException) {
            throw new IOException(UiText.Get("flash.backup_directory_invalid"), ex);
        }
    }

    internal static string ValidateWritableDirectory(string directory)
    {
        var full = FirmwareFlasher.NormalizeLocalBackupDirectory(directory);
        if (!Directory.Exists(full)) throw new IOException("Backup directory does not exist.");
        // A temporary exclusive create checks real writability. Never open,
        // read, truncate, overwrite or delete an existing user's file.
        string probe = Path.Combine(full, ".aibot-backup-check-" + Guid.NewGuid().ToString("N"));
        using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
        return full;
    }
}

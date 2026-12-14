using System.Text.Json;
using Tahti.Core.Settings;

namespace Tahti.Storage;

/// <summary>
/// 小窓を呼び出すキーの設定を、タスクとは別の JSON ファイルへ保存する。
/// </summary>
public sealed class ShortcutSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly string filePath;

    /// <summary>設定ファイルの保存先を指定する。</summary>
    /// <param name="filePath">設定ファイルのパス。</param>
    public ShortcutSettingsStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        this.filePath = filePath;
    }

    /// <summary>
    /// 保存したキーを読む。ファイルがない、読めない、値が不正なときは null を返し、起動を止めない。
    /// </summary>
    /// <returns>使える設定。読み込めなければ null。</returns>
    public ShortcutGesture? Load()
    {
        try
        {
            string json = File.ReadAllText(filePath);
            StoredShortcut? stored = JsonSerializer.Deserialize<StoredShortcut>(json, JsonOptions);
            if (stored is null)
            {
                return null;
            }

            var shortcut = new ShortcutGesture(stored.Modifiers, stored.VirtualKey);
            return shortcut.IsValid ? shortcut : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// 一時ファイルに書いてから置き換える。書き込みや置き換えに失敗しても、前回の設定を残す。
    /// </summary>
    /// <param name="shortcut">保存するキー。</param>
    /// <exception cref="ArgumentException">キーの組み合わせが不正。</exception>
    /// <exception cref="IOException">ファイルの書き込みや置き換えに失敗。</exception>
    public void Save(ShortcutGesture shortcut)
    {
        ArgumentNullException.ThrowIfNull(shortcut);
        if (!shortcut.IsValid)
        {
            throw new ArgumentException("保存できないショートカットキーです。", nameof(shortcut));
        }

        string? directory = Path.GetDirectoryName(Path.GetFullPath(filePath));
        if (directory is not null)
        {
            Directory.CreateDirectory(directory);
        }

        string temporaryPath = filePath + ".tmp";
        try
        {
            string json = JsonSerializer.Serialize(new StoredShortcut(shortcut.Modifiers, shortcut.VirtualKey), JsonOptions);
            File.WriteAllText(temporaryPath, json);
            File.Move(temporaryPath, filePath, overwrite: true);
        }
        finally
        {
            try
            {
                File.Delete(temporaryPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 片付けの失敗で、保存が失敗した本来の原因を置き換えない。
            }
        }
    }

    private sealed record StoredShortcut(ShortcutModifiers Modifiers, int VirtualKey);
}

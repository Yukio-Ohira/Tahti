using System.Text.Json;
using Tahti.Core.Placement;

namespace Tahti.Storage;

/// <summary>
/// 小窓の位置と大きさを、JSON のファイルに保存して読み込む（要件2.1）。
/// </summary>
/// <remarks>
/// <para>
/// タスクのデータ（SQLite）とは別のファイルに置く。位置と大きさは、タスクと関係のない設定であり、
/// 失っても既定の位置に戻るだけなので、SQLite の版（スキーマ）を上げずに済む単純な形にした。
/// </para>
/// <para>
/// 保存のときは、別の名前のファイルに書いてから置き換える。書き込みの途中で止まっても、前回の保存を壊さないためである。
/// </para>
/// </remarks>
public sealed class WindowPlacementStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly string filePath;

    /// <summary>
    /// 保存先のファイルを指定して作る。ファイルは、最初の保存で作られる。
    /// </summary>
    /// <param name="filePath">保存先のファイルのパス。</param>
    public WindowPlacementStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        this.filePath = filePath;
    }

    /// <summary>
    /// 保存した位置と大きさを読み込む。
    /// </summary>
    /// <remarks>
    /// ファイルがない、読めない、壊れているときは null を返す。小窓の位置は、失っても既定に戻るだけなので、
    /// 読み込みの失敗で起動を止めない（タスクのデータの読み込みとは扱いが違う）。
    /// </remarks>
    /// <returns>保存した位置と大きさ。使えるものがなければ null。</returns>
    public WindowBounds? Load()
    {
        try
        {
            if (!File.Exists(filePath))
            {
                return null;
            }

            string json = File.ReadAllText(filePath);
            StoredBounds? stored = JsonSerializer.Deserialize<StoredBounds>(json, JsonOptions);
            if (stored is null)
            {
                return null;
            }

            var bounds = new WindowBounds(stored.Left, stored.Top, stored.Width, stored.Height);
            return bounds.IsValid ? bounds : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// 位置と大きさを保存する。
    /// </summary>
    /// <param name="bounds">保存する位置と大きさ。</param>
    /// <exception cref="ArgumentException">値が不正なとき（有限でない数、幅や高さが正でない）。</exception>
    /// <exception cref="IOException">書き込めなかったとき。呼び出し側で、続行してよいかを決める。</exception>
    public void Save(WindowBounds bounds)
    {
        if (!bounds.IsValid)
        {
            throw new ArgumentException("保存できない位置と大きさです。", nameof(bounds));
        }

        string? directory = Path.GetDirectoryName(Path.GetFullPath(filePath));
        if (directory is not null)
        {
            Directory.CreateDirectory(directory);
        }

        // 別のファイルに書いてから置き換える。書き込みの途中で止まっても、前回の保存が残る
        string temporaryPath = filePath + ".tmp";
        string json = JsonSerializer.Serialize(new StoredBounds(bounds.Left, bounds.Top, bounds.Width, bounds.Height), JsonOptions);
        File.WriteAllText(temporaryPath, json);
        File.Move(temporaryPath, filePath, overwrite: true);
    }

    /// <summary>
    /// ファイルに書く形。画面の型（<see cref="WindowBounds"/>）の計算用の項目（右端など）を、ファイルに残さないための入れ物。
    /// </summary>
    private sealed record StoredBounds(double Left, double Top, double Width, double Height);
}

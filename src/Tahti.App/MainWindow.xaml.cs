using System.Windows;
using Tahti.Core.Tasks;

namespace Tahti.App;

/// <summary>
/// 小窓。
/// </summary>
public partial class MainWindow : Window
{
    /// <summary>
    /// 小窓を作り、画面の部品を初期化する。
    /// </summary>
    public MainWindow()
    {
        InitializeComponent();

        // 骨組みの動作確認として、Tahti.Core の型を参照して表示する。一覧の画面を作るときに、置き換える。
        int listedStateCount = Enum.GetValues<TaskState>().Count(static state => state.IsShownInList());
        StatusText.Text = $"Tahti（骨組み）一覧に出る状態: {listedStateCount}つ";
    }
}

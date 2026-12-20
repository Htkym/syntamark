using System.Text;

static class GuideCorpus
{
    internal static string[] Guides()
    {
        var pages = new string[45];
        string[] devices = ["店頭モニター", "受付の案内板", "構内地図", "屋外掲示板", "会議室の表示端末"];
        string[] tasks = ["初期設定", "予約配信", "明るさ調整", "時計の同期", "ログの採取", "映像の差し替え", "疎通確認", "障害時の切り戻し", "端末の交換"];
        for (int i = 0; i < pages.Length; i++)
        {
            var topic = devices[i % devices.Length] + "の" + tasks[i / devices.Length];
            var next = (i + 1) % pages.Length;
            var eol = i % 3 == 0 ? "\r\n" : "\n";
            var lines = new List<string> {
                "---", $"title: {topic}", $"order: {i + 1}", "---", "",
                $"# {topic}", "",
                $"この手順では、管理画面で対象の機器を選択し、現地の担当者と連絡を取りながら{topic}を進めます。",
                "先に表示内容のプレビューを開き、当日に流す番組の順番と開始時刻が予定表と一致していることを確認してください。", "",
                "## 作業前の確認", "",
                "- **管理者** の権限でログインし、画面右上に表示される拠点名が作業票の記載と一致していることを確認します。",
                $"- 端末一覧で `panel-{i:00}` を選び、直近の接続時刻が更新されていることを確認してください。",
                "- 開館中に作業する場合は一時的に代替の案内を表示し、画面の切り替えが完了するまで担当者を配置してください。", "",
                $"最新の手順は[運用ガイド](../guide-{next:00}.md#確認)を参照してください。変更内容に不明な点があれば、作業を始める前に管理者へ確認します。", "",
                "## 配信手順", "",
                "1. 管理画面の左側で配信先のグループを開きます。似た名前の拠点がある場合は設置場所と機器番号の両方を確認してください。",
                "2. 前回の配信設定を保存し、作業が失敗したときに元の表示へ戻せることを確認します。保存先は作業票に記入してください。",
                "3. 変更後の内容を下書きとして保存し、プレビューで文字が欠けていないか、画像の縦横比が変わっていないかを確認します。", "",
                "接続状況を管理端末から調べるには、次のコマンドを実行します。結果を作業記録に添付するときは個人情報を除いてください。", "",
                "```sh", $"display status --id panel-{i:00} --format json", "```", "",
                "> 応答が返るまでに数十秒かかることがあります。実行中に電源を切らず、確認画面に結果が表示されるまでお待ちください。", "",
                "## 確認", "",
                $"現地で表示を確認したら、[作業記録](/logs/{i})を開き、担当者の名前と実際の切り替え時刻を入力します。",
                "表示が切り替わらない場合は、端末の接続状況を確認してから再配信を試します。通信障害が続く場合は作業を中止してください。", ""
            };
            if (i % 3 == 0)
                lines.AddRange(["| 項目 | 期待値 |", "| --- | --- |", "| 通信 | 接続中 |", "| 配信 | 完了 |", ""]);
            if (i % 5 == 0)
                lines.AddRange(["- [ ] 配信時刻と端末の時計を照合する", "- [ ] 古い番組の予約を解除する", ""]);
            if (i % 7 == 0)
                lines.AddRange(["![設置図](./images/map.png)", "", "注意事項は[配信規則][rules]に従ってください。", "", "[rules]: /rules", ""]);
            string[] notes = [
                "操作の前後で設置場所の案内が読めることを確認し、周囲の明るさに合わせて見え方を点検します。",
                "設定を更新しても端末が古い情報を表示する場合は、最終受信時刻と管理画面の状態を比較してください。",
                "配信が終わったら現地の担当者へ連絡し、作業前に退避したファイルの保管期限と次回の点検日を共有します。",
                "複数の画面がある場合は、入口から順番にすべての表示を確認し、再生のずれがあれば機器番号ごとに記録します。",
                "回線が混雑する時間帯には配信を避け、更新が完了したことを確認してから次のグループの作業に進んでください。",
                "夜間の切り替えでは、翌朝の自動起動後にも同じ設定が維持されていることを確認してから作業を完了します。"];
            var remaining = 40 + (i < 10 ? 1 : 0) - lines.Count(s => s.Length != 0);
            for (var line = 0; line < remaining; line++)
            {
                var note = notes[(lines.Count + i) % notes.Length];
                if (line < 7)
                    note += History(i * 7 + line);
                if (line == remaining - 1)
                    note += FinalCheck(i < 16);
                lines.Add(note);
                if (lines.Count % 4 == 0 && line != remaining - 1)
                    lines.Add("");
            }
            pages[i] = string.Join(eol, lines) + eol;
        }
        return pages;
    }

    static string History(int index) =>
        $"履歴番号 {index:000} の作業では、端末側の一時保存領域に十分な空きがあることを確認し、処理中の画面と終了後の画面を記録しました。";

    static string FinalCheck(bool repeated) =>
        $"予備の端末で{(repeated ? "も" : "")}再生を確認し、店頭の画面に古い番組が残っていないことを管理者に報告しました。";

    internal static string Design()
    {
        var text = new StringBuilder("# 配信システムの設計\n\n");
        for (int i = 0; text.Length < 174500; i++)
        {
            text.Append($"## 配信グループ {i} の状態遷移\n\n");
            text.Append($"端末が `Ready` を通知したときだけ次の配信を開始する。[記録](#ログ-{i})には要求と応答の時刻を残す。\n");
            for (var j = 0; j < 3; j++)
                text.Append(History(i + j));
            text.Append(FinalCheck(false)).Append("\n\n");
            text.Append($"### ログ {i}\n\n```json\n{{\"group\":{i},\"state\":\"ready\",\"retry\":false}}\n```\n\n");
            for (var j = 0; j < 5; j++)
                text.Append(History(i + j));
            text.Append("作業の終了後には、現地の担当者にも表示の確認を依頼しました。\n\n");
        }
        for (var i = 986; i < 1000; i++)
            text.Append(History(i));
        return text.Append("予備の端末で再生を確認し、画面が正常に切り替わったことを管理者に報告しました。\n").ToString();
    }
}

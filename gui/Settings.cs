using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

internal sealed class Rule {
    public string target { get; set; }
    public string replacement { get; set; }
}
internal sealed class OutputSettings {
    public List<Rule> rules { get; set; }
    public string folder { get; set; }
    public Dictionary<string,List<string>> labels { get; set; }
    public List<PriorityTable> tables { get; set; }
}
internal sealed class PriorityTable {
    public string name { get; set; }
    public string source { get; set; }
    public bool enabled { get; set; }
    public Dictionary<string,List<string>> labels { get; set; }
}
internal sealed class CachedTable {
    public string name { get; set; }
    public string tag { get; set; }
    public TableFolder[] folder { get; set; }
}
internal sealed class TableFolder {
    public string name { get; set; }
    public TableChart[] songs { get; set; }
}
internal sealed class TableChart {
    public string md5 { get; set; }
    public string sha256 { get; set; }
}

internal sealed class SettingsWindow : Form {
    readonly DataGridView rules = new DataGridView();
    readonly DataGridView tables = new DataGridView();
    readonly CheckBox selectAll = new CheckBox();
    readonly TextBox folder = new TextBox();
    readonly string path = App.FilePath("output-format.json");
    readonly FlowLayoutPanel panel;
    readonly Timer dragScrollTimer = new Timer();
    bool updatingSelectAll;
    int dragRow = -1;
    int dragScrollDirection;

    public SettingsWindow() {
        Text = "orajaTimeStamper  出力設定";
        Width = 760; Height = 640; MinimumSize = new System.Drawing.Size(760,640);
        panel = App.Panel(this);
        panel.SizeChanged += delegate { ResizeTables(); };
        dragScrollTimer.Interval = 75;
        dragScrollTimer.Tick += delegate { ScrollDuringDrag(); };
        FormClosed += delegate { dragScrollTimer.Dispose(); };
        App.Label(panel,"難易度表の優先順位（上ほど優先。複数表にある譜面は最上位の有効な表を出力）");
        tables.Width = 700; tables.Height = 190;
        tables.AllowUserToAddRows = false; tables.AllowDrop = true;
        tables.RowHeadersVisible = false; tables.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        tables.Columns.Add(new DataGridViewCheckBoxColumn { Name="enabled", HeaderText="出力", Width=65 });
        tables.Columns.Add("name","難易度表");
        tables.Columns[1].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        tables.MouseDown += TableMouseDown; tables.MouseMove += TableMouseMove;
        tables.DragOver += TableDragOver;
        tables.DragLeave += delegate { dragScrollDirection = 0; dragScrollTimer.Stop(); };
        tables.DragDrop += TableDragDrop;
        panel.Controls.Add(tables);
        var tableButtons = App.Row(panel);
        selectAll.Text = "すべてにチェックする"; selectAll.AutoSize = true; selectAll.Checked = true;
        selectAll.CheckedChanged += delegate {
            if (updatingSelectAll) return;
            updatingSelectAll = true;
            foreach (DataGridViewRow row in tables.Rows) row.Cells[0].Value = selectAll.Checked;
            updatingSelectAll = false;
        };
        tables.CurrentCellDirtyStateChanged += delegate {
            if (tables.IsCurrentCellDirty) tables.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        tables.CellValueChanged += delegate(object sender, DataGridViewCellEventArgs e) {
            if (e.RowIndex >= 0 && e.ColumnIndex == 0) UpdateSelectAllState();
        };
        tableButtons.Controls.Add(selectAll);
        App.Button(tableButtons,"難易度表を再読み込み",ReloadTables);
        rules.Width = 552; rules.Height = 205;
        rules.AllowUserToAddRows = false;
        rules.Columns.Add("target","対象文字（1文字）");
        rules.Columns.Add("replacement","置き換え後（空欄で削除）");
        rules.Columns[0].Width = 155;
        rules.Columns[1].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        panel.Controls.Add(rules);
        var buttons = App.Row(panel);
        App.Button(buttons, "＋ 行を追加", delegate {
            int row = rules.Rows.Add();
            rules.CurrentCell = rules.Rows[row].Cells[0]; rules.BeginEdit(true);
        });
        App.Button(buttons, "選択行を削除", delegate {
            if (rules.CurrentRow != null) rules.Rows.RemoveAt(rules.CurrentRow.Index);
        });
        App.Label(panel,"beatoraja の table フォルダー（保存時に難易度表を読み込み）");
        var picker = App.Row(panel);
        folder.Width = 435; picker.Controls.Add(folder);
        App.Button(picker,"参照…", delegate {
            using (var dlg = new FolderBrowserDialog()) {
                if (Directory.Exists(folder.Text)) dlg.SelectedPath = folder.Text;
                if (dlg.ShowDialog(this) == DialogResult.OK) folder.Text = dlg.SelectedPath;
            }
        });
        App.Button(panel,"出力設定を保存", Save);
        ResizeTables();
        OutputSettings saved = File.Exists(path) ? App.Read<OutputSettings>(path) : null;
        if (saved != null) {
            folder.Text = saved.folder;
            if (saved.tables != null) foreach (var table in saved.tables) AddTable(table);
            foreach (var r in saved.rules) rules.Rows.Add(r.target,r.replacement);
        } else if (File.Exists(App.FilePath("config.json"))) {
            var cfg = App.Read<Dictionary<string,object>>(App.FilePath("config.json"));
            object src, dst, song;
            if (cfg.TryGetValue("replace_target",out src) && !String.IsNullOrEmpty(Convert.ToString(src)))
                rules.Rows.Add(src,cfg.TryGetValue("replace_text",out dst) ? dst : "");
            if (cfg.TryGetValue("song_db",out song) && !String.IsNullOrEmpty(Convert.ToString(song))) {
                var candidate = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(Convert.ToString(song))),"table");
                if (Directory.Exists(candidate)) folder.Text = candidate;
            }
        }
        if (rules.Rows.Count == 0) rules.Rows.Add();
        if (tables.Rows.Count == 0 && Directory.Exists(folder.Text)) ReloadTables();
        else UpdateSelectAllState();
    }

    void AddTable(PriorityTable table) {
        bool wasUpdating = updatingSelectAll;
        updatingSelectAll = true;
        try {
            int row = tables.Rows.Add(table.enabled,table.name);
            tables.Rows[row].Tag = table;
        } finally { updatingSelectAll = wasUpdating; }
    }

    void ReloadTables() {
        try {
            if (!Directory.Exists(folder.Text)) throw new DirectoryNotFoundException("table フォルダーを選択してください。");

            var previous = tables.Rows.Cast<DataGridViewRow>()
                .Select(row => new { Table=(PriorityTable)row.Tag, Enabled=Convert.ToBoolean(row.Cells[0].Value) })
                .ToList();
            var loaded = ReadTables(folder.Text);
            var ordered = new List<PriorityTable>();
            var used = new HashSet<PriorityTable>();

            // Keep existing order and checkbox state for tables that still exist.
            foreach (var old in previous) {
                var match = loaded.FirstOrDefault(table => !used.Contains(table) &&
                    ((!String.IsNullOrEmpty(old.Table.source) && String.Equals(table.source,old.Table.source,StringComparison.OrdinalIgnoreCase)) ||
                     (String.IsNullOrEmpty(old.Table.source) && String.Equals(table.name,old.Table.name,StringComparison.OrdinalIgnoreCase))));
                if (match == null) continue;
                match.enabled = old.Enabled;
                ordered.Add(match);
                used.Add(match);
            }
            // Newly discovered tables start enabled and follow the retained entries.
            foreach (var table in loaded) if (used.Add(table)) ordered.Add(table);

            tables.Rows.Clear();
            foreach (var table in ordered) AddTable(table);
            UpdateSelectAllState();
        } catch(Exception ex) { MessageBox.Show(this,ex.Message,"難易度表の読み込み"); }
    }

    void UpdateSelectAllState() {
        if (updatingSelectAll) return;
        updatingSelectAll = true;
        selectAll.Checked = tables.Rows.Cast<DataGridViewRow>().All(r => Convert.ToBoolean(r.Cells[0].Value));
        updatingSelectAll = false;
    }

    static List<PriorityTable> ReadTables(string dir) {
        var result = new List<PriorityTable>();
        var files = Directory.GetFiles(dir).Where(p => new[]{".bmt",".json"}.Contains(
            Path.GetExtension(p),StringComparer.OrdinalIgnoreCase)).OrderBy(p => p,StringComparer.Ordinal);
        foreach (string file in files) {
            try {
                using (Stream raw = File.OpenRead(file))
                using (Stream data = file.EndsWith(".bmt",StringComparison.OrdinalIgnoreCase)
                                    ? (Stream)new GZipStream(raw,CompressionMode.Decompress) : raw)
                using (var reader = new StreamReader(data)) {
                    var table = App.Json.Deserialize<CachedTable>(reader.ReadToEnd());
                    if (table == null || table.folder == null) continue;
                    var entry = new PriorityTable {
                        name = String.IsNullOrWhiteSpace(table.name) ?
                            (String.IsNullOrWhiteSpace(table.tag) ? Path.GetFileNameWithoutExtension(file) : table.tag) : table.name,
                        source = Path.GetFullPath(file),
                        enabled = true,
                        labels = new Dictionary<string,List<string>>(StringComparer.OrdinalIgnoreCase)
                    };
                    foreach (var f in table.folder) {
                        if (String.IsNullOrWhiteSpace(f.name) || f.songs == null) continue;
                        string label = f.name.Replace('\r',' ').Replace('\n',' ').Trim();
                        foreach (var chart in f.songs) {
                            foreach (var hash in new[]{chart.sha256,chart.md5}) {
                                if (hash == null || !Regex.IsMatch(hash,@"\A(?:[0-9a-fA-F]{32}|[0-9a-fA-F]{64})\z")) continue;
                                string key = hash.ToLowerInvariant();
                                List<string> list;
                                if (!entry.labels.TryGetValue(key,out list)) entry.labels[key] = list = new List<string>();
                                if (!list.Contains(label)) list.Add(label);
                            }
                        }
                    }
                    if (entry.labels.Count > 0) result.Add(entry);
                }
            } catch(Exception ex) { throw new InvalidDataException(Path.GetFileName(file)+" の読み込みに失敗しました。 "+ex.Message,ex); }
        }
        return result;
    }

    void TableMouseDown(object sender, MouseEventArgs e) {
        var hit = tables.HitTest(e.X,e.Y);
        dragRow = hit.RowIndex >= 0 && hit.ColumnIndex != 0 ? hit.RowIndex : -1;
    }
    void TableMouseMove(object sender, MouseEventArgs e) {
        if (dragRow >= 0 && e.Button == MouseButtons.Left)
            tables.DoDragDrop(tables.Rows[dragRow],DragDropEffects.Move);
    }

    void TableDragOver(object sender, DragEventArgs e) {
        e.Effect = DragDropEffects.Move;
        var point = tables.PointToClient(new System.Drawing.Point(e.X,e.Y));
        if (point.Y <= tables.ColumnHeadersHeight + 28) dragScrollDirection = -1;
        else if (point.Y >= tables.ClientSize.Height - 28) dragScrollDirection = 1;
        else dragScrollDirection = 0;
        if (dragScrollDirection == 0) dragScrollTimer.Stop();
        else if (!dragScrollTimer.Enabled) dragScrollTimer.Start();
    }

    void ScrollDuringDrag() {
        if (tables.Rows.Count == 0) return;
        int first = tables.FirstDisplayedScrollingRowIndex;
        if (first < 0) first = 0;
        int visible = Math.Max(1,tables.DisplayedRowCount(false));
        int lastFirst = Math.Max(0,tables.Rows.Count-visible);
        int next = Math.Max(0,Math.Min(lastFirst,first+dragScrollDirection));
        if (next == first) return;
        try { tables.FirstDisplayedScrollingRowIndex = next; }
        catch (InvalidOperationException) { }
    }

    void TableDragDrop(object sender, DragEventArgs e) {
        var source = e.Data.GetData(typeof(DataGridViewRow)) as DataGridViewRow;
        var point = tables.PointToClient(new System.Drawing.Point(e.X,e.Y));
        var hit = tables.HitTest(point.X,point.Y);
        int target = hit.RowIndex;
        dragScrollDirection = 0; dragScrollTimer.Stop();
        if (source == null || target < 0) return;
        var table = (PriorityTable)source.Tag;
        bool enabled = Convert.ToBoolean(source.Cells[0].Value);
        int insertion = target;
        var targetBounds = tables.GetRowDisplayRectangle(target,false);
        if (point.Y >= targetBounds.Top + targetBounds.Height/2) insertion++;
        if (source.Index < insertion) insertion--;
        if (source.Index == insertion) { dragRow = -1; return; }
        tables.Rows.Remove(source);
        insertion = Math.Max(0,Math.Min(insertion,tables.Rows.Count));
        tables.Rows.Insert(insertion,enabled,table.name);
        int row = insertion;
        tables.Rows[row].Tag = table;
        tables.ClearSelection(); tables.Rows[row].Selected = true;
        dragRow = -1;
    }

    void ResizeTables() {
        int availableWidth = Math.Max(640,panel.ClientSize.Width-panel.Padding.Horizontal-SystemInformation.VerticalScrollBarWidth-6);
        tables.Width = availableWidth;
        rules.Width = availableWidth;
        folder.Width = Math.Max(260,availableWidth-115);
        int extraHeight = Math.Max(0,panel.ClientSize.Height-600);
        tables.Height = 190+extraHeight;
    }

    void Save() {
        try {
            rules.EndEdit();
            var entries = new List<Rule>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (DataGridViewRow row in rules.Rows) {
                string ch = Convert.ToString(row.Cells[0].Value), dst = Convert.ToString(row.Cells[1].Value);
                if (ch == "") continue;
                if (!((ch.Length == 1 && !Char.IsSurrogate(ch[0])) || (ch.Length == 2 && Char.IsSurrogatePair(ch,0))))
                    throw new ArgumentException((row.Index+1)+" 行目の対象文字を1文字にしてください。");
                if ((ch+dst).IndexOfAny(new[]{'\0','\r','\n'}) >= 0) throw new ArgumentException("改行は入力できません。");
                if (!seen.Add(ch)) throw new ArgumentException("対象文字が重複しています: "+ch);
                entries.Add(new Rule{target=ch,replacement=dst});
            }
            var options = new OutputSettings {
                rules=entries, folder=folder.Text.Trim(),
                labels=new Dictionary<string,List<string>>(),
                tables=tables.Rows.Cast<DataGridViewRow>().Select(r => {
                    var table = (PriorityTable)r.Tag;
                    table.enabled = Convert.ToBoolean(r.Cells[0].Value);
                    return table;
                }).ToList()
            };
            App.Store(path, options);
            DialogResult = DialogResult.OK; Close();
        } catch(Exception ex) { MessageBox.Show(this,ex.Message,"出力設定"); }
    }
}

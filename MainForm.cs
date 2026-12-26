using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace XmlAttrReorder
{
    public class MainForm : Form
    {
        // 界面控件
        private TextBox txtTemplateFile;
        private TextBox txtSourceFile;
        private TextBox txtOutputFile;
        private TextBox txtTemplateRaw;
        private ListBox lstTags;
        private ListBox lstAttrs;
        private Button btnUp;
        private Button btnDown;
        private Button btnBrowseTemplate;
        private Button btnLoadTemplate;
        private Button btnBrowseSource;
        private Button btnBrowseOutput;
        private Button btnRun;
        private CheckBox chkBackup;
        private TextBox txtLog;
        private Label lblSelectedTag;

        // 模板顺序：标签名 → 属性顺序列表（界面上调整的就是这个）
        private readonly Dictionary<string, List<string>> _order =
            new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        private string _currentTag = null;

        // 输出编码
        private Encoding _outEncoding = new UTF8Encoding(false);

        public MainForm()
        {
            Text = "XML 属性顺序重排工具";
            Size = new Size(980, 760);
            MinimumSize = new Size(880, 660);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Microsoft YaHei UI", 9f);
            // 标题栏/任务栏图标统一取 exe 内嵌图标（app.ico = 系统应用程序图标）
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch (Exception) { }
            BuildUi();
        }

        private void BuildUi()
        {
            // ------- 顶部：三个文件选择 -------
            var fileArea = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                ColumnCount = 3,
                RowCount = 3,
                Height = 108,
                Padding = new Padding(12, 10, 12, 4)
            };
            fileArea.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            fileArea.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            fileArea.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            for (int r = 0; r < 3; r++) fileArea.RowStyles.Add(new RowStyle(SizeType.Absolute, 32f));

            fileArea.Controls.Add(MakeLabel("模板 XML："), 0, 0);
            txtTemplateFile = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, Margin = new Padding(3, 6, 3, 3) };
            fileArea.Controls.Add(txtTemplateFile, 1, 0);
            var pnlTpl = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(3, 2, 0, 0) };
            btnBrowseTemplate = MakeButton("浏览...", 76);
            btnBrowseTemplate.Click += (s, e) => BrowseFile(txtTemplateFile, "选择模板 XML", true);
            btnLoadTemplate = MakeButton("加载", 58);
            btnLoadTemplate.Click += (s, e) => LoadTemplateFile();
            pnlTpl.Controls.AddRange(new Control[] { btnBrowseTemplate, btnLoadTemplate });
            fileArea.Controls.Add(pnlTpl, 2, 0);

            fileArea.Controls.Add(MakeLabel("待处理 XML："), 0, 1);
            txtSourceFile = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, Margin = new Padding(3, 6, 3, 3) };
            fileArea.Controls.Add(txtSourceFile, 1, 1);
            btnBrowseSource = MakeButton("浏览...", 76);
            btnBrowseSource.Click += (s, e) => BrowseFile(txtSourceFile, "选择待处理 XML", true);
            fileArea.Controls.Add(btnBrowseSource, 2, 1);

            fileArea.Controls.Add(MakeLabel("输出 XML："), 0, 2);
            txtOutputFile = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(3, 6, 3, 3) };
            fileArea.Controls.Add(txtOutputFile, 1, 2);
            btnBrowseOutput = MakeButton("浏览...", 76);
            btnBrowseOutput.Click += (s, e) => BrowseSaveFile(txtOutputFile);
            fileArea.Controls.Add(btnBrowseOutput, 2, 2);

            // ------- 中部：模板顺序编辑区 -------
            var editor = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                ColumnCount = 3,
                RowCount = 3,
                Height = 340,
                Padding = new Padding(12, 4, 12, 4)
            };
            editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 26f));
            editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34f));
            editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40f));
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 26f));
            editor.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 40f));

            // 标题行
            editor.Controls.Add(new Label { Text = "标签列表（模板中出现的）", Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold) }, 0, 0);
            lblSelectedTag = new Label { Text = "属性顺序：未选择标签", Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold) };
            editor.Controls.Add(lblSelectedTag, 1, 0);
            editor.Controls.Add(new Label { Text = "模板原始内容（只读核对）", Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold) }, 2, 0);

            // 标签列表
            lstTags = new ListBox { Dock = DockStyle.Fill, Font = new Font("Consolas", 9f), IntegralHeight = false };
            lstTags.SelectedIndexChanged += (s, e) => LoadAttrsForSelectedTag();
            editor.Controls.Add(lstTags, 0, 1);

            // 属性顺序列表 + 上下按钮
            var pnlAttrs = new Panel { Dock = DockStyle.Fill };
            lstAttrs = new ListBox
            {
                Dock = DockStyle.Fill,
                Font = new Font("Consolas", 10f),
                IntegralHeight = false,
                TopIndex = 0
            };
            pnlAttrs.Controls.Add(lstAttrs);
            var pnlMove = new Panel { Dock = DockStyle.Right, Width = 40, Padding = new Padding(4, 60, 0, 0) };
            btnUp = new Button { Text = "↑", Dock = DockStyle.Top, Height = 30, Width = 32 };
            btnDown = new Button { Text = "↓", Dock = DockStyle.Top, Height = 30, Width = 32, Top = 36 };
            btnUp.Click += (s, e) => MoveAttr(-1);
            btnDown.Click += (s, e) => MoveAttr(1);
            pnlMove.Controls.Add(btnDown);
            pnlMove.Controls.Add(btnUp);
            pnlAttrs.Controls.Add(pnlMove);
            editor.Controls.Add(pnlAttrs, 1, 1);

            // 模板原文（只读）
            txtTemplateRaw = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                Dock = DockStyle.Fill,
                Font = new Font("Consolas", 9f),
                WordWrap = false,
                BackColor = Color.FromArgb(250, 250, 250)
            };
            editor.Controls.Add(txtTemplateRaw, 2, 1);

            // 提示行
            var hint = new Label
            {
                Text = "操作：加载模板 → 左侧选标签 → 中间用 ↑↓ 调整属性顺序 → 点“开始重排”。调整后的顺序实时生效，不必存回模板文件。",
                ForeColor = Color.Gray,
                Dock = DockStyle.Fill,
                Padding = new Padding(3, 12, 0, 0)
            };
            editor.Controls.Add(hint, 0, 2);
            editor.SetColumnSpan(hint, 3);

            // ------- 按钮区 -------
            var btnArea = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 44,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(12, 4, 12, 0)
            };
            btnRun = MakeButton("开始重排", 110);
            btnRun.BackColor = Color.FromArgb(24, 95, 165);
            btnRun.ForeColor = Color.White;
            btnRun.Click += (s, e) => RunReorder();
            chkBackup = new CheckBox { Text = "输出前备份原文件(.bak)", AutoSize = true, Margin = new Padding(14, 6, 0, 0) };
            btnArea.Controls.AddRange(new Control[] { btnRun, chkBackup });

            // ------- 日志区 -------
            txtLog = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                Dock = DockStyle.Fill,
                ScrollBars = ScrollBars.Vertical,
                Font = new Font("Consolas", 9f),
                BackColor = Color.White
            };
            var logPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 0, 12, 12) };
            logPanel.Controls.Add(txtLog);

            Controls.Add(logPanel);
            Controls.Add(btnArea);
            Controls.Add(editor);
            Controls.Add(fileArea);

            Log("就绪。加载模板后可直接在界面调整各标签的属性顺序。");
        }

        private Label MakeLabel(string text)
        {
            return new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 8, 8, 0) };
        }

        private Button MakeButton(string text, int width)
        {
            return new Button { Text = text, Width = width, Height = 28, Margin = new Padding(4, 2, 0, 2) };
        }

        private void BrowseFile(TextBox target, string title, bool xmlOnly)
        {
            var dlg = new OpenFileDialog
            {
                Title = title,
                Filter = xmlOnly ? "XML 文件 (*.xml)|*.xml|所有文件 (*.*)|*.*" : "所有文件 (*.*)|*.*",
                CheckFileExists = true
            };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            target.Text = dlg.FileName;
            if (target == txtTemplateFile) LoadTemplateFile();
        }

        private void BrowseSaveFile(TextBox target)
        {
            var dlg = new SaveFileDialog
            {
                Title = "选择输出文件",
                Filter = "XML 文件 (*.xml)|*.xml|所有文件 (*.*)|*.*",
                AddExtension = true,
                DefaultExt = "xml",
                FileName = string.IsNullOrEmpty(target.Text) ? "output.xml" : target.Text
            };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            target.Text = dlg.FileName;
        }

        private void LoadTemplateFile()
        {
            string path = txtTemplateFile.Text;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) { Log("模板文件不存在：" + path); return; }
            try
            {
                Encoding enc;
                string text = ReadText(path, out enc);
                txtTemplateRaw.Text = text;

                _order.Clear();
                Dictionary<string, List<string>> parsed = XmlAttrReorderer.ParseTemplate(text);
                foreach (var kv in parsed) _order[kv.Key] = new List<string>(kv.Value);

                lstTags.Items.Clear();
                foreach (string tag in _order.Keys) lstTags.Items.Add(tag);

                _currentTag = null;
                lstAttrs.Items.Clear();
                lblSelectedTag.Text = "属性顺序：未选择标签（共 " + _order.Count + " 种标签）";

                Log("已加载模板：" + path + "（编码 " + enc.WebName + "，解析出 " + _order.Count + " 种标签）");
            }
            catch (Exception ex)
            {
                Log("加载模板失败：" + ex.Message);
            }
        }

        private void LoadAttrsForSelectedTag()
        {
            string tag = lstTags.SelectedItem as string;
            if (string.IsNullOrEmpty(tag) || !_order.ContainsKey(tag)) return;
            _currentTag = tag;
            lstAttrs.Items.Clear();
            foreach (string a in _order[tag]) lstAttrs.Items.Add(a);
            lblSelectedTag.Text = "属性顺序：" + tag + "（用 ↑↓ 调整）";
            if (lstAttrs.Items.Count > 0) lstAttrs.SelectedIndex = 0;
        }

        private void MoveAttr(int delta)
        {
            if (string.IsNullOrEmpty(_currentTag) || !_order.ContainsKey(_currentTag)) return;
            int idx = lstAttrs.SelectedIndex;
            if (idx < 0) return;
            int target = idx + delta;
            if (target < 0 || target >= lstAttrs.Items.Count) return;

            List<string> list = _order[_currentTag];
            string tmp = list[idx];
            list[idx] = list[target];
            list[target] = tmp;

            lstAttrs.Items.Clear();
            foreach (string a in list) lstAttrs.Items.Add(a);
            lstAttrs.SelectedIndex = target;
            Log("已调整 " + _currentTag + " 的属性顺序：" + string.Join(", ", list.ToArray()));
        }

        private void RunReorder()
        {
            string srcPath = txtSourceFile.Text;
            string outPath = txtOutputFile.Text;

            if (string.IsNullOrEmpty(srcPath) || !File.Exists(srcPath)) { Log("错误：待处理 XML 不存在。"); return; }
            if (_order.Count == 0) { Log("错误：模板顺序为空，请先加载模板。"); return; }
            if (string.IsNullOrEmpty(outPath)) { Log("错误：请指定输出文件。"); return; }

            try
            {
                Log("开始重排，共 " + _order.Count + " 种标签的顺序规则。");
                Encoding srcEnc;
                string sourceText = ReadText(srcPath, out srcEnc);
                _outEncoding = srcEnc;
                Log("待处理文件编码：" + srcEnc.WebName);

                XmlAttrReorderer.Result result = XmlAttrReorderer.Reorder(sourceText, _order);

                if (chkBackup.Checked && !string.Equals(Path.GetFullPath(srcPath), Path.GetFullPath(outPath), StringComparison.OrdinalIgnoreCase))
                {
                    string bak = srcPath + ".bak";
                    File.Copy(srcPath, bak, true);
                    Log("已备份原文件：" + bak);
                }

                WriteText(outPath, result.Output);

                Log("处理完成：");
                Log("  扫描标签 " + result.TagsScanned + " 个；重排 " + result.TagsReordered + " 个；模板未覆盖保持原样 " + result.TagsNoTemplate + " 个。");
                Log("  输出文件：" + outPath);
                if (result.TagsReordered == 0)
                    Log("  提示：没有标签的属性顺序发生变化。请检查界面上的顺序是否与源文件不同，或标签名是否匹配。");
            }
            catch (Exception ex)
            {
                Log("处理失败：" + ex);
            }
        }

        /// <summary>读文件并按 BOM / 严格 UTF-8 探测编码，编码通过 out 回传。</summary>
        private static string ReadText(string path, out Encoding usedEncoding)
        {
            byte[] bytes = File.ReadAllBytes(path);

            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                usedEncoding = new UTF8Encoding(true);
                return new UTF8Encoding(false).GetString(bytes, 3, bytes.Length - 3);
            }
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            {
                usedEncoding = new UnicodeEncoding(false, true);
                return new UnicodeEncoding(false, false).GetString(bytes, 2, bytes.Length - 2);
            }
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            {
                usedEncoding = new UnicodeEncoding(true, true);
                return new UnicodeEncoding(true, false).GetString(bytes, 2, bytes.Length - 2);
            }

            var strict = new UTF8Encoding(false, true);
            try
            {
                string s = strict.GetString(bytes);
                usedEncoding = new UTF8Encoding(false);
                return s;
            }
            catch (DecoderFallbackException)
            {
                usedEncoding = Encoding.Default;
                return Encoding.Default.GetString(bytes);
            }
        }

        private void WriteText(string path, string text)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, text, _outEncoding);
        }

        private void Log(string msg)
        {
            txtLog.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg + Environment.NewLine);
            txtLog.ScrollToCaret();
        }
    }
}

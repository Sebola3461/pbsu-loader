using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace PbsuLoader
{
    /// <summary>Lista dos mods opcionais instalados, para ligar e desligar sem removê-los.</summary>
    sealed class ModsWindow : Form
    {
        const int PageMargin = 24;

        readonly ModSelection _selection;
        readonly Dictionary<string, CheckBox> _boxes = new Dictionary<string, CheckBox>(StringComparer.OrdinalIgnoreCase);
        readonly ToolTip _descriptions = new ToolTip { AutoPopDelay = 20000 };
        bool _refreshing;

        internal AccentButton SaveButton { get; }
        internal IReadOnlyDictionary<string, CheckBox> Boxes => _boxes;
        internal LinkLabel DisableAllLink { get; }

        public ModsWindow(ModSelection selection, LauncherText text)
        {
            _selection = selection;
            Text = "PBSLoader";
            Font = Tema.FonteCorpo;
            BackColor = Tema.Superficie;
            ForeColor = Tema.Texto;
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(560, 480);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            HandleCreated += (s, e) => Tema.AplicarBarraEscura(this);

            bool isEmpty = selection.Mods.Count == 0;
            SaveButton = new AccentButton { Text = text["mods.save"], Font = Tema.FonteRotulo, IsAccent = true, DialogResult = DialogResult.OK, Visible = !isEmpty };
            var cancel = new AccentButton { Text = text[isEmpty ? "mods.close" : "action.cancel"], Font = Tema.FonteRotulo, DialogResult = DialogResult.Cancel };
            DisableAllLink = CreateLink(text["mods.disable_all"], () => ChangeAll(false));
            var enableAll = CreateLink(text["mods.enable_all"], () => ChangeAll(true));
            enableAll.Visible = DisableAllLink.Visible = !isEmpty;

            Controls.Add(BuildList());
            Controls.Add(BuildButtons(enableAll, cancel));
            Controls.Add(BuildHeader(text, isEmpty));
            AcceptButton = isEmpty ? cancel : SaveButton;
            CancelButton = cancel;
        }

        static LinkLabel CreateLink(string text, Action action)
        {
            var link = new LinkLabel
            {
                Text = text, AutoSize = true, LinkColor = Tema.TextoSecundario, ActiveLinkColor = Tema.Texto,
                LinkBehavior = LinkBehavior.HoverUnderline, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 16, 0),
            };
            link.LinkClicked += (s, e) => action();
            return link;
        }

        static Control BuildHeader(LauncherText text, bool isEmpty)
        {
            var header = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, Padding = new Padding(PageMargin - 3, 18, PageMargin, 12) };
            header.Controls.Add(new Label { Text = text["mods.title"].ToUpperInvariant(), AutoSize = true, Font = Tema.FonteTituloGrande, Margin = new Padding(0, 0, 0, 6) });
            header.Controls.Add(new Label { Text = text[isEmpty ? "mods.empty" : "mods.message"], AutoSize = true, Font = Tema.FonteCorrida, ForeColor = Tema.TextoSecundario, MaximumSize = new Size(510, 0), Margin = Padding.Empty });
            header.Paint += (s, e) =>
            {
                using (var accent = new SolidBrush(Tema.Primario)) e.Graphics.FillRectangle(accent, 0, 0, header.Width, 3 * header.DeviceDpi / 96);
            };
            return header;
        }

        Control BuildList()
        {
            var list = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, WrapContents = false, FlowDirection = FlowDirection.TopDown, BackColor = Tema.Campo, Padding = new Padding(PageMargin, 10, 0, 10) };
            foreach (var mod in _selection.Mods)
            {
                var box = new AccentCheckBox
                {
                    Text = mod.Name + (mod.Version.Length > 0 ? "  ·  " + mod.Version : ""), Checked = _selection.EnabledIds.Contains(mod.Id),
                    Font = Tema.FonteCorrida, Margin = new Padding(0, 3, 0, 3),
                };
                box.CheckedChanged += (s, e) => { if (!_refreshing) Change(mod.Id, box.Checked); };
                if (mod.Description.Length > 0) _descriptions.SetToolTip(box, mod.Description);
                _boxes[mod.Id] = box;
                list.Controls.Add(box);
            }
            return list;
        }

        Control BuildButtons(LinkLabel enableAll, AccentButton cancel)
        {
            var bar = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 60, ColumnCount = 5, RowCount = 1, Padding = new Padding(PageMargin - 3, 0, PageMargin, 0) };
            bar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var controls = new Control[] { enableAll, DisableAllLink, new Panel { Height = 0 }, cancel, SaveButton };
            for (int column = 0; column < controls.Length; column++)
            {
                bar.ColumnStyles.Add(column == 2 ? new ColumnStyle(SizeType.Percent, 100) : new ColumnStyle(SizeType.AutoSize));
                bar.Controls.Add(controls[column], column, 0);
            }
            cancel.Anchor = SaveButton.Anchor = AnchorStyles.None;
            cancel.Margin = new Padding(0, 0, 8, 0);
            SaveButton.Margin = Padding.Empty;
            return bar;
        }

        void Change(string id, bool enabled)
        {
            _selection.Set(id, enabled);
            ShowSelection();
        }

        void ChangeAll(bool enabled)
        {
            _selection.SetAll(enabled);
            ShowSelection();
        }

        void ShowSelection()
        {
            _refreshing = true;
            foreach (var box in _boxes) box.Value.Checked = _selection.EnabledIds.Contains(box.Key);
            _refreshing = false;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _descriptions.Dispose();
            base.Dispose(disposing);
        }
    }
}

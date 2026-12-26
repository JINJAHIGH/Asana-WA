using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class BrowserForm
{
    readonly TabCommand direction = new TabCommand(TabCommand.Symbol.Vertical);
    readonly TabCommand collapse = new TabCommand(TabCommand.Symbol.Collapse);
    readonly TabCommand more = new TabCommand(TabCommand.Symbol.More);
    readonly Label tabCount = new Label { TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.FromArgb(79, 81, 89),
        Font = new Font("Yu Gothic UI", 9.5F, FontStyle.Bold), AutoEllipsis = true };
    bool verticalTabs, compactTabs, groupClosing;
    int TabPx(int units) { return (int)Math.Round(units * DeviceDpi / 96.0); }

    void InstallTabBar()
    {
        header.Dock = DockStyle.Top;
        header.BackColor = strip.BackColor = TabButton.Band;
        header.Height = 40;
        strip.WrapContents = false;
        strip.AutoScroll = true;
        strip.Paint += DrawTabInsert;
        plus.Enabled = false;
        plus.Click += async delegate { await OpenHome(); };
        direction.Click += delegate { ChangeLayout(!verticalTabs, false); };
        collapse.Click += delegate { ChangeLayout(true, !compactTabs); };
        more.Click += delegate {
            bool left = verticalTabs && !compactTabs;
            appMenu.Show(more, new Point(left ? 0 : more.Width, compactTabs ? 0 : more.Height),
                compactTabs ? ToolStripDropDownDirection.AboveRight :
                left ? ToolStripDropDownDirection.BelowRight : ToolStripDropDownDirection.BelowLeft);
        };
        strip.Controls.Add(plus);
        header.Controls.AddRange(new Control[] { strip, direction, collapse, more, tabCount });
        header.SizeChanged += delegate { ArrangeHeaders(); };
        DpiChanged += delegate { if (!closing) BeginInvoke(new Action(ArrangeHeaders)); };
        SizeChanged += delegate { if (verticalTabs) ArrangeHeaders(); };
        Shown += delegate { ArrangeHeaders(); };
        appMenu.Items.Add("新しいタブ", null, async delegate { await OpenHome(); });
        appMenu.Items.Add("閲覧履歴", null, delegate { ShowHub("history"); });
        appMenu.Items.Add(new ToolStripSeparator());
        var toggle = new ToolStripMenuItem("縦型タブ", null, delegate { ChangeLayout(!verticalTabs, false); });
        appMenu.Items.Add(toggle);
        appMenu.Opening += delegate { toggle.Checked = verticalTabs; };
        appMenu.Items.Add("すべてのウィンドウを表示", null, delegate {
            foreach (var window in session.Windows.ToArray()) window.Reveal();
        });
        appMenu.Items.Add(new ToolStripSeparator());
        session.Notifications.AddMenuItems(appMenu, false);
        appMenu.Items.Add(new ToolStripSeparator());
        appMenu.Items.Add("設定…", null, delegate { ShowHub("settings"); });
        appMenu.Items.Add("終了", null, async delegate { await session.ExitApplication(); });
        ModernMenu.Apply(appMenu);
        SetCommandTip(more, "アプリメニュー");
        SetCommandTip(plus, "新しいタブ");
        ApplyTabLayout(false, false);
    }

    void SetCommandTip(TabCommand button, string name)
    {
        button.AccessibleName = name;
        titles.SetToolTip(button, name);
        button.Invalidate();
    }

    internal void ApplyTabLayout(bool vertical, bool compact)
    {
        if (closing || IsDisposed) return;
        if (dragging != null) CancelTabDrag();
        verticalTabs = vertical; compactTabs = vertical && compact;
        SuspendLayout(); header.SuspendLayout();
        try {
            strip.AutoScrollPosition = Point.Empty;
            strip.FlowDirection = vertical ? FlowDirection.TopDown : FlowDirection.LeftToRight;
            header.Dock = vertical ? DockStyle.Left : DockStyle.Top;
            direction.Visible = !compactTabs;
            direction.Glyph = vertical ? TabCommand.Symbol.Horizontal : TabCommand.Symbol.Vertical;
            SetCommandTip(direction, vertical ? "横型タブに切り替え" : "縦型タブに切り替え");
            collapse.Visible = vertical;
            collapse.Glyph = compactTabs ? TabCommand.Symbol.Expand : TabCommand.Symbol.Collapse;
            SetCommandTip(collapse, compactTabs ? "タブを展開" : "タブを折りたたむ");
            tabCount.Visible = plus.ShowLabel = vertical && !compactTabs;
            plus.Invalidate();
        } finally { header.ResumeLayout(); ResumeLayout(); }
        ArrangeHeaders();
        if (selected != null && !selected.Closed) strip.ScrollControlIntoView(selected.Header);
    }

    void ArrangeHeaders()
    {
        if (arranging || closing || IsDisposed) return;
        arranging = true;
        strip.SuspendLayout();
        try {
            int row = TabPx(32), outer = TabPx(40), gap = TabPx(4), unit = TabPx(1);
            int width;
            strip.Padding = new Padding(gap, TabPx(3), gap, TabPx(3));
            var margin = new Padding(unit);
            if (verticalTabs) {
                int wide = Math.Min(TabPx(234), Math.Max(TabPx(165), ClientSize.Width - TabPx(454)));
                int bottom = compactTabs ? outer : 0;
                int height = Math.Max(1, header.ClientSize.Height - outer - bottom);
                bool scrolling = (row + margin.Vertical) * (tabs.Count+1) + strip.Padding.Vertical > height;
                int scrollbar = scrolling ? SystemInformation.VerticalScrollBarWidth : 0;
                header.Width = compactTabs ? TabPx(52) + scrollbar : wide;
                width = Math.Max(row, header.Width - strip.Padding.Horizontal - margin.Horizontal - scrollbar);
                direction.SetBounds(gap, gap, row, row);
                tabCount.SetBounds(outer+gap, 0, Math.Max(1, header.Width-3*outer-gap), outer);
                tabCount.Text = "タブ  " + tabs.Count;
                collapse.SetBounds(compactTabs ? (header.Width-row)/2 : header.Width-outer-row, gap, row, row);
                more.SetBounds(compactTabs ? (header.Width-row)/2 : header.Width-row-gap,
                    compactTabs ? header.Height-outer+gap : gap, row, row);
                strip.SetBounds(0, outer, header.Width, height);
            } else {
                int space = Math.Max(1, header.ClientSize.Width - 2*outer);
                int available = space - row - strip.Padding.Horizontal - margin.Horizontal;
                width = Math.Max(TabPx(88), Math.Min(TabPx(210), available/Math.Max(1, tabs.Count) - margin.Horizontal));
                int scrollbar = (width + margin.Horizontal)*tabs.Count > available ? SystemInformation.HorizontalScrollBarHeight : 0;
                header.Height = outer + scrollbar;
                direction.SetBounds(gap, gap, row, row);
                more.SetBounds(header.Width-row-gap, gap, row, row);
                strip.SetBounds(outer, 0, space, header.Height);
            }
            plus.Size = new Size(verticalTabs ? width : row, row);
            plus.Margin = margin;
            for (int i = 0; i < tabs.Count; i++) {
                var tab = tabs[i];
                tab.Header.Margin = margin;
                tab.Header.Size = new Size(width, row);
                tab.Header.Vertical = verticalTabs;
                tab.Header.CompactNumber = compactTabs ? i+1 : 0;
                tab.CloseButton.Visible = !compactTabs;
                tab.CloseButton.SetBounds(width-TabPx(28), gap, TabPx(24), TabPx(24));
                tab.Header.Invalidate();
                strip.Controls.SetChildIndex(tab.Header, i);
            }
            strip.Controls.SetChildIndex(plus, tabs.Count);
        } finally { strip.ResumeLayout(); arranging = false; }
        strip.Invalidate();
    }

    void DrawTabInsert(object sender, PaintEventArgs e)
    {
        if (insertion < 0 || tabs.Count == 0) return;
        bool last = insertion >= tabs.Count;
        var h = tabs[last ? tabs.Count-1 : insertion].Header;
        using (var pen = new Pen(Color.FromArgb(232, 60, 78), TabPx(2))) {
            if (verticalTabs) {
                int y = last ? h.Bottom : h.Top-1;
                e.Graphics.DrawLine(pen, h.Left, y, h.Right, y);
            } else {
                int x = last ? h.Right : h.Left-1;
                e.Graphics.DrawLine(pen, x, h.Top, x, h.Bottom);
            }
        }
    }

    static ContextMenuStrip MakeTabMenu(BrowserTab tab)
    {
        var menu = new ContextMenuStrip();
        var detach = menu.Items.Add("別ウィンドウに移動", null, delegate { tab.Owner.DetachTab(tab, Cursor.Position); });
        var previous = menu.Items.Add("左へ移動", null, delegate { tab.Owner.ReorderTab(tab, tab.Owner.tabs.IndexOf(tab)-1); });
        var next = menu.Items.Add("右へ移動", null, delegate { tab.Owner.ReorderTab(tab, tab.Owner.tabs.IndexOf(tab)+1); });
        menu.Items.Add(new ToolStripSeparator());
        var organize = new ToolStripMenuItem("タブを整理");
        menu.Items.Add(organize);
        var after = organize.DropDownItems.Add("以降のタブを閉じる", null, async delegate { await tab.Owner.CloseGroup(tab, TabGroup.After); });
        var others = organize.DropDownItems.Add("以外を閉じる", null, async delegate { await tab.Owner.CloseGroup(tab, TabGroup.Others); });
        var duplicates = organize.DropDownItems.Add("重複を整理", null, async delegate { await tab.Owner.CloseGroup(tab, TabGroup.Duplicates); });
        var close = menu.Items.Add("タブを閉じる", null, async delegate { await tab.Owner.CloseTab(tab); });
        menu.Opening += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
            var owner = tab.Owner;
            int index = owner.tabs.IndexOf(tab);
            if (index < 0 || !owner.CanOrganize(tab)) { e.Cancel = true; return; }
            previous.Text = owner.verticalTabs ? "上へ移動" : "左へ移動";
            next.Text = owner.verticalTabs ? "下へ移動" : "右へ移動";
            previous.Enabled = index > 0; next.Enabled = index+1 < owner.tabs.Count;
            detach.Enabled = tab.View.CoreWebView2 != null;
            after.Enabled = next.Enabled;
            others.Enabled = owner.tabs.Count > 1;
            duplicates.Enabled = owner.GroupTargets(tab, TabGroup.Duplicates).Count > 0;
            close.Text = owner.tabs.Count == 1 ? "タブを閉じて常駐" : "タブを閉じる";
        };
        ModernMenu.Apply(menu);
        return menu;
    }

    internal enum TabGroup { After, Others, Duplicates }
    bool CanOrganize(BrowserTab tab)
    {
        return !closing && !session.Exiting && !windowClosePending && !groupClosing &&
            !tab.Closed && tab.Owner == this && !tabs.Any(t => t.ClosePending);
    }

    // Exact URLs retain query, fragment and inbox story identity. A title alone is
    // never enough to decide two pages (possibly with distinct edits) are duplicates.
    static string DuplicateKey(BrowserTab tab)
    {
        if (tab.Closed || tab.Crashed || tab.View.CoreWebView2 == null) return null;
        try {
            string url = tab.View.CoreWebView2.Source;
            return NotificationBridge.Trusted(url) ? url : null;
        } catch (InvalidOperationException) { return null; }
          catch (System.Runtime.InteropServices.COMException) { return null; }
    }

    List<BrowserTab> GroupTargets(BrowserTab anchor, TabGroup group)
    {
        if (group == TabGroup.After) return tabs.Skip(tabs.IndexOf(anchor)+1).ToList();
        if (group == TabGroup.Others) return tabs.Where(t => t != anchor).ToList();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var duplicates = new List<BrowserTab>();
        foreach (var tab in tabs.OrderBy(t => t == anchor ? 0 : t == selected ? 1 : 2)) {
            string key = DuplicateKey(tab);
            if (key != null && !seen.Add(key)) duplicates.Add(tab);
        }
        return duplicates;
    }

    internal async Task CloseGroup(BrowserTab anchor, TabGroup group)
    {
        if (!CanOrganize(anchor) || !tabs.Contains(anchor)) return;
        var targets = GroupTargets(anchor, group);
        if (targets.Count == 0) return;
        groupClosing = true;
        try {
            if (targets.Contains(selected)) SelectTab(anchor);
            targets.Reverse();
            foreach (var target in targets) {
                if (closing || session.Exiting || anchor.Closed || anchor.Owner != this || tabs.Count <= 1) break;
                if (target.Closed || target.Owner != this) continue;
                if (group == TabGroup.Duplicates && !GroupTargets(anchor, group).Contains(target)) continue;
                if (!await CloseTab(target)) break; // Respect the page's beforeunload cancellation.
            }
        } finally { groupClosing = false; }
    }
}

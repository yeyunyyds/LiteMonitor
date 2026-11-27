using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.Json;
using System.Windows.Forms;
using LiteMonitor.src.Core;
using LiteMonitor.src.UI.Controls;
using LiteMonitor.src.Core.Actions;

namespace LiteMonitor.src.UI.SettingsPage
{
    public class MonitorPage : SettingsPageBase
    {
        private Panel _container;
        private bool _isLoaded = false;
        private string _lastDataSignature = ""; // ★★★ 性能优化：数据指纹

        private Panel _headerPanel; 

        
        private Label _lblCol1; 
        private Label _lblCol2; 
        private Label _lblColUnit;
        private Label _lblCol3; 
        private Label _lblCol4; 

        private List<MonitorItemConfig> _workingList;

        public MonitorPage()
        {
            this.BackColor = UIColors.MainBg;
            this.Dock = DockStyle.Fill;
            this.Padding = new Padding(0);

            _container = new BufferedPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                Padding = UIUtils.S(new Padding(20, 5, 20, 0))
            };
            this.Controls.Add(_container);

            InitHeader();
            this.Controls.SetChildIndex(_container, 0); 
        }

        private void InitHeader()
        {
            _headerPanel = new Panel
            {
                Dock = DockStyle.Top, Height = UIUtils.S(34), BackColor = UIColors.MainBg, 
                Padding = UIUtils.S(new Padding(20, 0, 20, 0))
            };

            _lblCol1 = CreateHeaderLabel(); _lblCol2 = CreateHeaderLabel();
            _lblColUnit = CreateHeaderLabel(); 
            _lblCol3 = CreateHeaderLabel(); _lblCol4 = CreateHeaderLabel();
            _headerPanel.Controls.AddRange(new Control[] { _lblCol1, _lblCol2, _lblColUnit, _lblCol3, _lblCol4 });

            this.Controls.Add(_headerPanel);
        }

        private Label CreateHeaderLabel() => new Label { AutoSize = true, ForeColor = UIColors.TextSub, Font = UIFonts.Bold(8F), Visible = true };
        

        // ★★★ 性能优化核心：按需加载 ★★★
        public override void OnShow()
        {
            base.OnShow();
            if (Config == null) return;


            // 1. 计算数据指纹 (Data Signature)
            // 只要 Config.MonitorItems 的内容（Keys的组合）没变，我们就不需要重新加载
            string currentSig = GenerateSignature();

            // 2. 脏检查：如果已加载且指纹未变，直接返回！(0ms 耗时)
            if (_isLoaded && currentSig == _lastDataSignature) 
            {
                return; 
            }

            // 3. 数据变了（例如在插件页添加了新项），执行全量加载
            try
            {
                var json = JsonSerializer.Serialize(Config.MonitorItems);
                _workingList = JsonSerializer.Deserialize<List<MonitorItemConfig>>(json) ?? new List<MonitorItemConfig>();

                var liveMap = Config.MonitorItems.ToDictionary(x => x.Key, x => x);
                foreach (var item in _workingList)
                {
                    if (liveMap.TryGetValue(item.Key, out var liveItem))
                    {
                        item.DynamicLabel = liveItem.DynamicLabel;
                        item.DynamicTaskbarLabel = liveItem.DynamicTaskbarLabel;
                    }
                }
            }
            catch
            {
                _workingList = new List<MonitorItemConfig>();
            }

            _lastDataSignature = currentSig;
            ReloadList();
            
            _isLoaded = true;
        }

        private string GenerateSignature()
        {
            if (Config?.MonitorItems == null) return "null";
            
            // [Fix] Include DynamicLabel in signature to detect label updates (Plugin Sync)
            var sb = new System.Text.StringBuilder();
            sb.Append(Config.MonitorItems.Count);
            
            foreach (var item in Config.MonitorItems)
            {
                sb.Append('|');
                sb.Append(item.Key);
                // 动态属性
                sb.Append(':');
                sb.Append(item.DynamicLabel ?? ""); 
                sb.Append(':');
                sb.Append(item.DynamicTaskbarLabel ?? "");
                
                // ★★★ 新增：必须包含用户可编辑的属性，否则修改后切回 Tab 不会刷新 ★★★
                sb.Append(':');
                sb.Append(item.UserLabel ?? "");      // 名称
                sb.Append(':');
                sb.Append(item.UnitPanel ?? "null");  // 主面板单位 (null表示默认)
                sb.Append(':');
                sb.Append(item.VisibleInPanel ? "1" : "0"); // 可见性也建议加上

            }
            return sb.ToString();
        }

        private void ReloadList()
        {
            if (_container == null || _container.IsDisposed) return;
            
            _container.SuspendLayout();
            
            try 
            {
                UpdateLanguageCacheFromWorkingList();

                // 清理旧控件
                for (int i = _container.Controls.Count - 1; i >= 0; i--)
                {
                    var control = _container.Controls[i];
                    if (control is GroupBlock block)
                    {
                        block.Header.MoveUp -= GroupHeader_MoveUp; block.Header.MoveDown -= GroupHeader_MoveDown;
                        foreach (var row in block.RowsPanel.Controls.OfType<MonitorItemRow>()) { row.MoveUp -= Row_MoveUp; row.MoveDown -= Row_MoveDown; }
                    }
                    else if (control is MonitorItemRow row)
                    {
                        row.MoveUp -= Row_MoveUp; row.MoveDown -= Row_MoveDown;
                    }
                    _container.Controls.RemoveAt(i);
                    control.Dispose();
                }

                UpdateHeaderLayout();

                var controlsToAdd = new List<Control>();
                var spacer = new Panel { Dock = DockStyle.Top, Height = UIUtils.S(30), BackColor = Color.Transparent };
                controlsToAdd.Add(spacer);

                    var items = _workingList.OrderBy(x => x.SortIndex).ToList();
                    var groups = items.GroupBy(x => x.UIGroup);
                    
                    foreach (var g in groups.Reverse())
                    {
                        var block = CreateGroupBlock(g.Key, g.ToList());
                        controlsToAdd.Add(block);
                    }
                
                _container.Controls.AddRange(controlsToAdd.ToArray());

            // 底部提示文案
            var bottomLabel = new Label 
            { 
                Text = LanguageManager.T("Menu.MonitorItemTip"), 
                AutoSize = true, 
                ForeColor = UIColors.TextSub, 
                Font = new Font("Microsoft YaHei UI", 8.5F),
                Dock = DockStyle.Bottom,
                Padding = new Padding(0, 25, 20, 10)
            };
            _container.Controls.Add(bottomLabel);
            }
            finally
            {
                _container.ResumeLayout();
            }

            _isLoaded = true;
        }

        private void UpdateLanguageCacheFromWorkingList()
        {
            if (_workingList == null) return;
            
            LanguageManager.ClearOverrides();
            if (Config.GroupAliases != null)
            {
                foreach (var kv in Config.GroupAliases)
                    LanguageManager.SetOverride(UIUtils.Intern("Groups." + kv.Key), kv.Value);
            }
            
            foreach (var item in _workingList)
            {
                // [Fix] Use MetricLabelResolver to get the best available label (User > InfoService > Dynamic)
                // This ensures that plugin items show their dynamic labels even in the settings list
                string resolvedLabel = MetricLabelResolver.ResolveLabel(item);
                if (!string.IsNullOrEmpty(resolvedLabel))
                    LanguageManager.SetOverride(UIUtils.Intern("Items." + item.Key), resolvedLabel);

                string resolvedShort = MetricLabelResolver.ResolveShortLabel(item);
                if (!string.IsNullOrEmpty(resolvedShort))
                    LanguageManager.SetOverride(UIUtils.Intern("Short." + item.Key), resolvedShort);
            }
        }

        private void SyncUIToWorkingList()
        {
            foreach (Control c in _container.Controls)
            {
                if (c is MonitorItemRow row) row.SyncToConfig();
                else if (c is GroupBlock block)
                {
                    foreach (Control rc in block.RowsPanel.Controls)
                        if (rc is MonitorItemRow r) r.SyncToConfig();
                }
            }
        }

        private void UpdateHeaderLayout()
        {
            int y = UIUtils.S(10); 
            int offset = UIUtils.S(20); 

            _lblCol1.Text = LanguageManager.T("Menu.MonitorItem");
            _lblCol1.Location = new Point(MonitorLayout.X_COL1 + offset, y);

            _lblCol2.Text = LanguageManager.T("Menu.name");
            _lblCol2.Location = new Point(MonitorLayout.X_COL2 + offset, y);

            _lblColUnit.Text = LanguageManager.T("Menu.Unit");
            _lblColUnit.Location = new Point(MonitorLayout.X_COL_UNIT + offset, y);

            _lblCol3.Text = LanguageManager.T("Menu.showHide"); 
            _lblCol3.Location = new Point(MonitorLayout.X_COL3 + offset, y);

            _lblCol4.Text = LanguageManager.T("Menu.sort");
            _lblCol4.Location = new Point(MonitorLayout.X_COL4 + offset, y);
        }

        private GroupBlock CreateGroupBlock(string groupKey, List<MonitorItemConfig> items)
        {
            string alias = Config.GroupAliases.ContainsKey(groupKey) ? Config.GroupAliases[groupKey] : "";
            var header = new MonitorGroupHeader(groupKey, alias);
            var rowsPanel = new Panel { Dock = DockStyle.Top, AutoSize = true, BackColor = Color.White };
            var block = new GroupBlock(header, rowsPanel);

            header.MoveUp += GroupHeader_MoveUp;
            header.MoveDown += GroupHeader_MoveDown;
            header.ToggleGroup += (s, checkState) => 
            {
                foreach(MonitorItemRow row in rowsPanel.Controls) row.SetPanelChecked(checkState);
            };
            header.Tag = block;

            var rows = new List<Control>();
            for (int i = items.Count - 1; i >= 0; i--)
            {
                var row = new MonitorItemRow(items[i], false);
                row.MoveUp += Row_MoveUp; row.MoveDown += Row_MoveDown;
                rows.Add(row);
            }
            rowsPanel.Controls.AddRange(rows.ToArray());
            
            return block;
        }

        private void GroupHeader_MoveUp(object sender, EventArgs e) { if (sender is MonitorGroupHeader h && h.Tag is GroupBlock b) MoveControl(b, -1); }
        private void GroupHeader_MoveDown(object sender, EventArgs e) { if (sender is MonitorGroupHeader h && h.Tag is GroupBlock b) MoveControl(b, 1); }
        private void Row_MoveUp(object sender, EventArgs e) { if (sender is Control r) MoveControl(r, -1); }
        private void Row_MoveDown(object sender, EventArgs e) { if (sender is Control r) MoveControl(r, 1); }
        
        private void MoveControl(Control c, int dir)
        {
            var p = c.Parent as ScrollableControl; if (p == null) return;
            
            // [Fix] 防止 WinForms 自动滚动跳动
            p.SuspendLayout();
            var scroll = p.AutoScrollPosition;
            
            int idx = p.Controls.GetChildIndex(c); 
            int newIdx = idx - dir; 
            if (newIdx >= 0 && newIdx < p.Controls.Count) p.Controls.SetChildIndex(c, newIdx);

            p.AutoScrollPosition = new Point(Math.Abs(scroll.X), Math.Abs(scroll.Y));
            p.ResumeLayout(false);
            p.PerformLayout();
        }

        private void SaveToWorkingList()
        {
            if (_workingList == null) return;

            SyncUIToWorkingList();

                int idx = 0;
                var blocks = _container.Controls.Cast<Control>().Reverse().OfType<GroupBlock>();
                foreach (var block in blocks)
                {
                    string alias = block.Header.InputAlias.Inner.Text.Trim();
                    string defName = LanguageManager.GetOriginal("Groups." + block.Header.GroupKey);
                    if (!string.IsNullOrEmpty(alias) && alias != defName) 
                        Config.GroupAliases[block.Header.GroupKey] = alias;
                    else 
                        Config.GroupAliases.Remove(block.Header.GroupKey);

                    foreach (MonitorItemRow row in block.RowsPanel.Controls.Cast<Control>().Reverse())
                        row.Config.SortIndex = idx++;
                }
        }

        public override void Save()
        {
            if (!_isLoaded || Config == null || _workingList == null) return;
            
            SaveToWorkingList();
            
            // Delegate logic to SettingsOperations
            SettingsChanger.UpdateMonitorList(Config, _workingList, false);
        }


        private class GroupBlock : Panel
        {
            public MonitorGroupHeader Header { get; }
            public Panel RowsPanel { get; }
            public GroupBlock(MonitorGroupHeader header, Panel rowsPanel)
            {
                Header = header; RowsPanel = rowsPanel;
                Dock = DockStyle.Top; AutoSize = true;
                Padding = UIUtils.S(new Padding(0, 0, 0, 20));
                var card = new LiteCard { Dock = DockStyle.Top };
                card.Controls.Add(rowsPanel); card.Controls.Add(header);
                Controls.Add(card);
            }
        }
    }
}

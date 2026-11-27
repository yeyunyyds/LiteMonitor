using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using LiteMonitor.src.Core;
using LiteMonitor.src.Core.Actions;
using LiteMonitor.src.UI.Helpers;

namespace LiteMonitor.src.UI.Helpers
{
    /// <summary>
    /// 菜单监控项生成助手
    /// 职责：生成监控项列表、处理分组、排序、动态标签及首次校准提示
    /// </summary>
    public static class MenuMonitorHelper
    {
        public static ToolStripMenuItem Build(MainForm form, Settings cfg, UIController? ui, bool isTaskbarMode)
        {
            var monitorRoot = new ToolStripMenuItem(LanguageManager.T("Menu.MonitorItemDisplay"));



            // [Optimization] Shared handler for Panel items
            EventHandler onPanelItemCheck = (s, e) => 
            {
                if (s is ToolStripMenuItem item && item.Tag is MonitorItemConfig conf)
                {
                    conf.VisibleInPanel = item.Checked;
                    cfg.Save();
                    // 在菜单交互中，无需重建菜单 (rebuildMenus: false)
                    AppActions.ApplyMonitorLayout(ui, form, rebuildMenus: false);

                }
            };

                // --- 模式 B: 主界面 (HOST分组 + 组内排序) ---
                var sortedItems = cfg.MonitorItems.OrderBy(x => x.SortIndex).ToList();
                var groups = sortedItems.GroupBy(x => x.UIGroup); // 利用 UIGroup 自动识别 HOST

                // 辅助函数：创建单个菜单项
                ToolStripMenuItem CreateItemMenu(MonitorItemConfig itemConfig)
                {
                     // [Refactor] 使用统一解析器
                    string labelResolved = MetricLabelResolver.ResolveLabel(itemConfig);

                    // Label: Resolved > Loc(Items.Key) > Key
                    string def = LanguageManager.T(UIUtils.Intern("Items." + itemConfig.Key));
                    if (def.StartsWith("Items.")) 
                    {
                        def = itemConfig.Key;
                        // [Fix] Handle untranslated plugin keys
                        if (def.StartsWith("DASH.") && def.Contains("."))
                        {
                            int lastDot = def.LastIndexOf('.');
                            if (lastDot >= 0) def = def.Substring(lastDot + 1);
                        }
                    }
                    
                    string finalLabel = !string.IsNullOrEmpty(labelResolved) ? labelResolved : def;

                    var itemMenu = new ToolStripMenuItem(finalLabel)
                    {
                        Checked = itemConfig.VisibleInPanel,
                        CheckOnClick = true,
                        Tag = itemConfig // Store context
                    };

                    itemMenu.CheckedChanged += onPanelItemCheck;

                        
                    return itemMenu;
                }

                // 定义需要纯开关模式的组 (点击组名即全开/全关，无子项)
                var toggleGroups = new HashSet<string> { "DISK", "NET" };

                foreach (var g in groups)
                {
                    // 分组标题
                    string gName = LanguageManager.T(UIUtils.Intern("Groups." + g.Key));
                    if (cfg.GroupAliases.ContainsKey(g.Key)) gName = cfg.GroupAliases[g.Key];
                    
                    if (toggleGroups.Contains(g.Key))
                    {
                        // 磁盘/网络/流量：纯开关模式 (无子项)
                        // 使用 CheckOnClick = true 简化逻辑，自动处理 UI 勾选状态
                        var groupItem = new ToolStripMenuItem(gName)
                        {
                            CheckOnClick = true,
                            Checked = g.Any(x => x.VisibleInPanel)
                        };
                        
                        // 事件: 状态改变时同步到所有子项
                        groupItem.CheckedChanged += (s, e) => 
                        {
                            bool newState = groupItem.Checked;
                            foreach (var itemConfig in g)
                                itemConfig.VisibleInPanel = newState;
                            
                            cfg.Save();
                            // 在菜单交互中，无需重建菜单 (rebuildMenus: false)
                            AppActions.ApplyMonitorLayout(ui, form, rebuildMenus: false);
                        };
                        
                        monitorRoot.DropDownItems.Add(groupItem);
                    }
                    else
                    {
                        // 其他组：平铺模式 (标题不可点 + 子项列表)
                        monitorRoot.DropDownItems.Add(new ToolStripMenuItem(gName) { Enabled = false, ForeColor = Color.Gray });
                        foreach (var itemConfig in g)
                        {
                            monitorRoot.DropDownItems.Add(CreateItemMenu(itemConfig));
                        }
                    }
                    
                    monitorRoot.DropDownItems.Add(new ToolStripSeparator());
                }
                
                // 删掉最后多余的分割线
                if (monitorRoot.DropDownItems.Count > 0 && monitorRoot.DropDownItems[monitorRoot.DropDownItems.Count - 1] is ToolStripSeparator)
                    monitorRoot.DropDownItems.RemoveAt(monitorRoot.DropDownItems.Count - 1);

            return monitorRoot;
        }
    }
}

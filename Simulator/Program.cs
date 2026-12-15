using DiceTycoon.Shared.Rules;

// Simulator：3 个 AI 对打 N 局做数值平衡（Day 2 实现）。目前只验证配表能加载。
var tables = ConfigLoader.LoadDefault();
Console.WriteLine($"[Simulator] 配表已加载：地图 {tables.TbMap.DataList.Count} 张，地产 {tables.TbProperty.DataList.Count} 块，卡牌 {tables.TbCard.DataList.Count} 张");
Console.WriteLine("[Simulator] 规则引擎和 AI 尚未实现（Day 2 提示词 ③④）");

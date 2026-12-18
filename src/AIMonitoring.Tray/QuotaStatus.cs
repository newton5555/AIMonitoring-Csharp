using System.Text.Json;

namespace AIMonitoring.Tray;

internal static class QuotaStatus
{
    private static string? Text(JsonElement row, string key) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    private static decimal? Amount(JsonElement row, string key) =>
        row.TryGetProperty(key, out var n) && n.ValueKind == JsonValueKind.Number && n.TryGetDecimal(out var v) && v >= 0 ? v : null;

    private static string Stamp(JsonElement row) =>
        DateTimeOffset.TryParse(Text(row.GetProperty("health"), "observedAt"), out var at) ? $" · {at.LocalDateTime:HH:mm}" : "";

    private static string Qoder(JsonElement[] rows, string edition)
    {
        if (edition is not ("cn" or "global")) return "等待确认 Qoder 版本";
        foreach (var id in new[] { "current-cli", "desktop-" + edition })
        {
            var candidates = rows.Where(q => Text(q, "sourceId") == id &&
                Text(q.GetProperty("health"), "state") == "fresh" && q.TryGetProperty("creditQuota", out var quota)
                && Text(quota, "edition") == edition).ToArray();
            if (candidates.Length > 1) return "存在多个额度来源，请检查配置";
            if (candidates.Length == 0) continue;
            var row = candidates[0];
            var quota = row.GetProperty("creditQuota");
            var parts = new List<string>();
            foreach (var (key,label) in new[] { ("included","套餐"), ("addOn","附加"), ("organization","组织") })
            {
                if (!quota.TryGetProperty(key, out var bucket) || Text(bucket, "unit") != "credits") continue;
                if (key == "organization" && (!bucket.TryGetProperty("available", out var available) || available.ValueKind != JsonValueKind.True)) continue;
                var total = Amount(bucket, "total");
                var used = Amount(bucket, "used");
                var left = Amount(bucket, "remaining") ?? (total >= used ? total - used : null);
                if (total == 0) continue;
                if (left != null) parts.Add($"{label}余 {left:0.##}" + (total > 0 ? $"/{total:0.##}" : ""));
                else if (used != null) parts.Add($"{label}已用 {used:0.##}");
            }
            var source = id == "current-cli" ? "CLI" : "桌面端";
            var exceeded = quota.TryGetProperty("quotaExceeded", out var flag) && flag.ValueKind == JsonValueKind.True;
            if (exceeded) source += " · 额度已耗尽";
            if (!exceeded && parts.Count == 0)
                parts.Add(Amount(quota, "overallUsedPercent") is > 0 and <= 100 and var pct ? $"总余量 {100-pct:0.##}%" : "无有效积分总量");
            return source + Stamp(row) + (parts.Count == 0 ? "" : "\n" + string.Join(" · ", parts));
        }
        var desktop = rows.FirstOrDefault(q => Text(q, "sourceId") == "desktop-" + edition);
        var reason = Text(rows.FirstOrDefault(q => Text(q, "sourceId") == "current-cli"), "failureCode") switch
        {
            "authorization-required" or "authorization-expired" => "请在 CLI 重新登录",
            "cli-not-installed" => "未找到独立 CLI",
            "cli-version-unsupported" or "cli-query-capability-unavailable" => "CLI 版本不支持查询",
            _ => "暂无有效 CLI 额度"
        };
        return reason + "\n" + (desktop.ValueKind == JsonValueKind.Object && Text(desktop.GetProperty("health"), "state") == "stale"
            ? "桌面快照已过期" + Stamp(desktop) : "请打开对应版本的桌面用量页");
    }

    public static Dictionary<string,string> Describe(JsonElement frame)
    {
        var result = new Dictionary<string,string>();
        var qoder = frame.GetProperty("agents").EnumerateArray().FirstOrDefault(a => Text(a, "provider") == "qoder");
        foreach (var group in frame.GetProperty("quotas").EnumerateArray().GroupBy(q => q.GetProperty("provider").GetString()!))
        {
            if (group.Key == "qoder")
            {
                result[group.Key] = Qoder(group.ToArray(), Text(qoder,"qoderEdition") ?? "");
                continue;
            }
            var rows = group.Where(q => Text(q.GetProperty("health"), "state") == "fresh")
                .OrderByDescending(q => DateTimeOffset.TryParse(Text(q.GetProperty("health"),"observedAt"),out var t) ? t : DateTimeOffset.MinValue)
                .ThenByDescending(q => Text(q,"sourceId") == "headless").ToArray();
            var active = group.Key == "antigravity" ? rows.Take(1) : rows;
            var windows = active.SelectMany(q => q.GetProperty("windows").EnumerateArray())
                .Where(w => Amount(w,"remainingPercent") <= 100 &&
                    (!DateTimeOffset.TryParse(Text(w,"resetsAt"),out var at) || at > DateTimeOffset.UtcNow)).ToArray();
            if (group.Key == "codex")
            {
                result[group.Key] = windows.Length > 0 ? $"已获取 {windows.Length} 个额度窗口" : "暂无有效额度";
                continue;
            }
            var parts = new List<string>();
            foreach (var (seconds,label) in new[] { (18000,"5h"), (604800,"周") })
            {
                var matches = windows.Where(w => Amount(w,"durationSeconds") == seconds &&
                    (group.Key != "antigravity" || Text(w,"limitId") == "gemini")).ToArray();
                if (matches.Length == 1 && Amount(matches[0],"remainingPercent") is { } n)
                    parts.Add(label + " 余 " + (n is > 0 and < 1 ? "<1" : n.ToString("0.#")) + "%");
            }
            result[group.Key] = parts.Count > 0 ? string.Join(" · ", parts) + Stamp(rows[0]) : Text(group.First(),"failureCode") switch
            {
                "statusline-not-configured" => "尚未配置状态栏，点击诊断",
                "statusline-waiting" => "等待 Claude Code 状态栏首次上报",
                "statusline-no-quota" => "状态栏未提供订阅额度",
                "statusline-stale" => "额度已过期，等待新会话上报",
                "statusline-invalid" => "状态栏格式异常，点击诊断",
                _ => "暂无有效额度"
            };
        }
        if (frame.TryGetProperty("antigravityRefresh", out var attempt) && attempt.ValueKind == JsonValueKind.Object)
        {
            var message = Text(attempt,"status") switch
            {
                "pending" => "正在查询…",
                "paused" => "已暂停，验证后请手动查询",
                "verification-required" => "需验证账号 · 终端运行 agy usage",
                "authorization-required" => "请登录后重新查询",
                "cli-not-installed" => "未找到标准安装的 agy.exe",
                "cli-version-unsupported" => "请升级 AGY CLI",
                "query-timeout" => "查询超时",
                "preflight-unconfirmed" => "无法确认网络连接",
                "updated" => null,
                _ => "本次查询未获得额度"
            };
            if (message != null) result["antigravity"] = result.TryGetValue("antigravity", out var current) && current.Contains('%')
                ? current + "\n" + message : message;
        }
        return result;
    }
}

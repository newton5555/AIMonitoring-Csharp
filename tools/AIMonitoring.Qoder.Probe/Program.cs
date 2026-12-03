using System.Diagnostics;
using System.Text.Json;
using AIMonitoring.Agents.Qoder;
using AIMonitoring.Subscriptions.Qoder;

const string Mode = "AIM_QODER_PROBE_MODE";
const string PidFile = "AIM_QODER_PROBE_PID_FILE";

if (args is ["--sdk"] && Environment.GetEnvironmentVariable(Mode) is { } scenario)
{
    var pidFile = Environment.GetEnvironmentVariable(PidFile);
    if (pidFile is not null) File.WriteAllText(pidFile, Environment.ProcessId.ToString());
    while (await Console.In.ReadLineAsync() is { } line)
    {
        using var doc = JsonDocument.Parse(line);
        var frame = doc.RootElement;
        if (frame.GetProperty("type").GetString() != "control_request") return 5;
        var id = frame.GetProperty("request_id").GetString();
        var request = frame.GetProperty("request");
        var method = request.GetProperty("type").GetString();
        async Task Success(object result) => await Console.Out.WriteLineAsync(JsonSerializer.Serialize(
            new { type = "control_response", response = new { subtype = "success", request_id = id, response = result } }));
        async Task Error(string code) => await Console.Out.WriteLineAsync(JsonSerializer.Serialize(
            new { type = "control_response", response = new { subtype = "error", request_id = id, code, error = "synthetic" } }));
        if (method == "daemon.initialize")
        {
            if (request.GetProperty("auth").GetProperty("type").GetString() != "qodercli" ||
                request.GetProperty("daemon_protocol_version").GetInt32() != 2) return 6;
            if (scenario == "auth-required") { await Error("AUTH_REQUIRED"); continue; }
            await Success(new { daemon_protocol_version = 2, daemon_version = "fixture",
                capabilities = scenario == "no-capability" ? new[] {"multi_session_v2"} : new[] {"multi_session_v2","daemon_queries_v1"} });
        }
        else if (method == "daemon.get_usage_info")
        {
            if (scenario == "auth-expired") { await Error("AUTH_EXPIRED"); continue; }
            if (scenario == "cancel") { await Task.Delay(TimeSpan.FromSeconds(60)); return 0; }
            if (scenario == "malformed") { await Console.Out.WriteLineAsync("{broken"); continue; }
            if (scenario == "oversize") { await Console.Out.WriteLineAsync(new string('x', 1024 * 1024 + 1)); continue; }
            using var reply = JsonDocument.Parse("""{"usage":{"usageType":"credits","userType":"fixture","totalUsagePercentage":25,"userQuota":{"unit":"credits","total":100,"used":25,"remaining":75,"percentage":25}}}""");
            await Success(reply.RootElement);
        }
        else if (method == "daemon.shutdown") { await Success(new { }); return 0; }
        else return 7; // no prompts, login or other methods permitted
    }
    return 0;
}

if (args is ["--real"] or ["--real-cn"])
{
    var edition = args[0] == "--real-cn" ? "cn" : "global";
    var path = QoderCliDiscovery.Find(edition: edition) ?? throw new InvalidOperationException("CLI missing.");
    var observation = await new QoderCliQuotaClient(path, edition: edition).ReadAsync();
    var quota = observation.CreditQuota ?? throw new InvalidOperationException("No quota.");
    Console.WriteLine(JsonSerializer.Serialize(new { scenario="real-quota", edition=quota.Edition,
        included=quota.Included is not null, addOn=quota.AddOn is not null, organization=quota.Organization is not null,
        percentageAvailable=quota.OverallUsedPercent is not null, processCompleted=true }));
    return 0;
}

if (args is ["--local-credits"])
{
    var home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".qoder");
    var temp = Path.Combine(Path.GetTempPath(),"aim-qoder-real-"+Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(temp);
    try
    {
        var ledger=new QoderCreditLedger(Path.Combine(temp,"credits.db"));
        var scanner=new QoderCreditScanner(home,QoderEdition.Global,ledger);
        QoderCreditScan? scan=null;
        for(var i=0;i<6;i++)
        {
            scan=scanner.Scan(TimeSpan.FromSeconds(15));
            Console.WriteLine(JsonSerializer.Serialize(new { scenario="real-credits-scan", pass=i+1,
                scan.DiscoveredFiles,scan.FailedFiles,scan.DeferredFiles,scan.CompleteLines,scan.Complete }));
            if(scan.Complete || (scan.FailedFiles>0 && scan.DeferredFiles==0)) break;
        }
        var now=DateTimeOffset.UtcNow;
        var stats=new QoderCreditStatistics(ledger,TimeZoneInfo.Local).Read(QoderEdition.Global,now,
            scan is {Complete:true,DiscoveredFiles:>0},default);
        var sessions=new QoderSessionScanner(home).Scan(now,default);
        Console.WriteLine(JsonSerializer.Serialize(new { scenario="real-local-summary",stats.Complete,
            todayKnown=stats.Today is not null,monthKnown=stats.MonthToDate is not null,yearKnown=stats.YearToDate is not null,
            sessions=sessions.Sessions.Length,sessionFailures=sessions.Coverage?.FailedFiles,sessionDeferred=sessions.Coverage?.DeferredFiles }));
    }
    finally { Directory.Delete(temp,true); }
    return 0;
}

var root=Path.Combine(Path.GetTempPath(),"aim-qoder-probe-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    foreach(var file in Directory.EnumerateFiles(AppContext.BaseDirectory))
        File.Copy(file,Path.Combine(root,Path.GetFileName(file)));
    var apphost=Path.Combine(root,"AIMonitoring.Qoder.Probe"+(OperatingSystem.IsWindows()?".exe":""));
    var exe=Path.Combine(root,OperatingSystem.IsWindows()?"qodercli.exe":"qodercli");
    File.Copy(apphost,exe);
    if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(exe,File.GetUnixFileMode(apphost));
    foreach(var (name, expected) in new (string,Type?)[] {
        ("success",null),("auth-required",typeof(QoderCliAuthRequiredException)),
        ("auth-expired",typeof(QoderCliAuthExpiredException)),("no-capability",typeof(QoderCliCapabilityException)),
        ("malformed",typeof(QoderCliQueryException)),("oversize",typeof(QoderCliQueryException)),
        ("cancel",typeof(OperationCanceledException)) })
    {
        var pidFile=Path.Combine(root,name+".pid");
        Environment.SetEnvironmentVariable(Mode,name);
        Environment.SetEnvironmentVariable(PidFile,pidFile);
        using var cancel=new CancellationTokenSource();
        if(name=="cancel")cancel.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            var actual=await new QoderCliQuotaClient(exe).ReadAsync(cancel.Token);
            if(expected is not null || actual.CreditQuota?.OverallUsedPercent!=25)
                throw new InvalidOperationException("Unexpected probe result "+name);
        }
        catch(Exception e) when (expected?.IsAssignableFrom(e.GetType())==true) { }
        if(!File.Exists(pidFile))throw new InvalidOperationException("Missing child process marker "+name);
        var pid=int.Parse(File.ReadAllText(pidFile),System.Globalization.CultureInfo.InvariantCulture);
        try
        {
            using var child=Process.GetProcessById(pid);
            if(!child.HasExited) throw new InvalidOperationException("Child survived "+name);
        }
        catch(ArgumentException) { }
        Console.WriteLine(JsonSerializer.Serialize(new { scenario=name, passed=true, childExited=true }));
    }
}
finally
{
    Environment.SetEnvironmentVariable(Mode,null);
    Environment.SetEnvironmentVariable(PidFile,null);
    Directory.Delete(root,true);
}
return 0;

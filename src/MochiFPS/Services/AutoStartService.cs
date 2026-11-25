using System;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Text;

namespace MochiFPS.Services;

/// <summary>
/// Manages Windows Task Scheduler logon auto-start with native boot delay (PT{n}S)
/// and HighestAvailable run level so the app starts cleanly with zero delay-wait memory overhead.
/// </summary>
public sealed class AutoStartService
{
    private const string TaskName = "MochiFPS_AutoStart";

    public (bool Success, string Message) ApplyAutoStart(bool enabled, int delaySeconds, bool startMinimized)
    {
        delaySeconds = Math.Clamp(delaySeconds, 0, 600);

        if (!enabled)
        {
            return RemoveTask();
        }

        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            return (false, "无法定位当前程序路径。");
        }

        string workingDir = Path.GetDirectoryName(exePath) ?? string.Empty;
        string arguments = startMinimized ? "--minimized" : string.Empty;
        string delayIso = $"PT{delaySeconds}S";
        string userId = $"{Environment.UserDomainName}\\{Environment.UserName}";

        string xml = $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.4"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo>
    <Description>MochiFPS 游戏帧率与硬件监控开机自启动任务（延迟 {delaySeconds} 秒）</Description>
    <Author>MochiFPS</Author>
  </RegistrationInfo>
  <Triggers>
    <LogonTrigger>
      <Enabled>true</Enabled>
      <UserId>{SecurityElement.Escape(userId)}</UserId>
      <Delay>{delayIso}</Delay>
    </LogonTrigger>
  </Triggers>
  <Principals>
    <Principal id=""Author"">
      <UserId>{SecurityElement.Escape(userId)}</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>HighestAvailable</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>true</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <IdleSettings>
      <StopOnIdleEnd>false</StopOnIdleEnd>
      <RestartOnIdle>false</RestartOnIdle>
    </IdleSettings>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>false</Hidden>
    <RunOnlyIfIdle>false</RunOnlyIfIdle>
    <WakeToRun>false</WakeToRun>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>7</Priority>
  </Settings>
  <Actions Context=""Author"">
    <Exec>
      <Command>{SecurityElement.Escape(exePath)}</Command>
      <Arguments>{SecurityElement.Escape(arguments)}</Arguments>
      <WorkingDirectory>{SecurityElement.Escape(workingDir)}</WorkingDirectory>
    </Exec>
  </Actions>
</Task>";

        string tempXmlPath = Path.Combine(Path.GetTempPath(), $"MochiFPS_Task_{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(tempXmlPath, xml, Encoding.Unicode);
            var (exitCode, output) = RunSchtasks($"/Create /TN \"{TaskName}\" /XML \"{tempXmlPath}\" /F");
            if (exitCode == 0)
            {
                return (true, delaySeconds > 0
                    ? $"已启用开机自启（开机登录后延迟 {delaySeconds} 秒启动）"
                    : "已启用开机自启（登录后立即启动）");
            }

            return (false, $"创建计划任务失败：{output}");
        }
        catch (Exception ex)
        {
            return (false, $"配置开机自启失败：{ex.Message}");
        }
        finally
        {
            try
            {
                if (File.Exists(tempXmlPath)) File.Delete(tempXmlPath);
            }
            catch
            {
                // Ignore temp file cleanup error
            }
        }
    }

    public (bool Success, string Message) RemoveTask()
    {
        try
        {
            var (exitCode, output) = RunSchtasks($"/Delete /TN \"{TaskName}\" /F");
            // Exit code 0 = deleted; exit code 1 often means task did not exist
            if (exitCode == 0 || output.Contains("cannot find", StringComparison.OrdinalIgnoreCase) ||
                output.Contains("找不到", StringComparison.OrdinalIgnoreCase))
            {
                return (true, "已关闭开机自启");
            }

            return (false, $"移除计划任务失败：{output}");
        }
        catch (Exception ex)
        {
            return (false, $"移除开机自启失败：{ex.Message}");
        }
    }

    public bool IsTaskRegistered()
    {
        try
        {
            var (exitCode, _) = RunSchtasks($"/Query /TN \"{TaskName}\"");
            return exitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static (int ExitCode, string Output) RunSchtasks(string arguments)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            }
        };

        process.Start();
        string stdOut = process.StandardOutput.ReadToEnd();
        string stdErr = process.StandardError.ReadToEnd();
        process.WaitForExit(5000);

        string combined = string.IsNullOrWhiteSpace(stdErr) ? stdOut : $"{stdOut} {stdErr}";
        return (process.ExitCode, combined.Trim());
    }
}

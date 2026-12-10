using GHelper.Helpers;
using System.Diagnostics;

namespace GHelper.Gpu
{
    /// <summary>
    /// Turns the discrete NVIDIA GPU off/on through Windows Device Manager
    /// (Disable-PnpDevice / Enable-PnpDevice). Meant for models without
    /// ASUS Eco mode support, e.g. 2020 Zephyrus G14 (GA401).
    /// </summary>
    public static class DGpuDeviceControl
    {
        const string FindDevice = "Get-PnpDevice -Class Display -ErrorAction SilentlyContinue | Where-Object { $_.FriendlyName -like '*NVIDIA*' } | Select-Object -First 1";

        /// <summary>true = enabled, false = disabled, null = no NVIDIA device found</summary>
        public static bool? GetStatus()
        {
            try
            {
                string status = ProcessHelper.RunCMD("powershell", $"-Command \"({FindDevice}).Status\"", timeoutMs: 10000);
                if (string.IsNullOrWhiteSpace(status)) return null;
                return status.Contains("OK");
            }
            catch (Exception ex)
            {
                Logger.WriteLine($"Can't get dGPU device status: {ex.Message}");
                return null;
            }
        }

        /// <summary>Enables or disables the dGPU. Shows a UAC prompt if G-Helper isn't elevated. Returns true on success.</summary>
        public static bool SetEnabled(bool enable)
        {
            string verb = enable ? "Enable-PnpDevice" : "Disable-PnpDevice";
            string script = $"try {{ $d = {FindDevice}; if (-not $d) {{ exit 2 }}; {verb} -InstanceId $d.InstanceId -Confirm:$false -ErrorAction Stop; exit 0 }} catch {{ exit 1 }}";

            // Release NVAPI handles before the device goes away
            if (!enable) HardwareControl.DisposeGpuControl();

            try
            {
                using var process = new Process();
                process.StartInfo.FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
                process.StartInfo.Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -Command \"{script.Replace("\"", "\\\"")}\"";
                process.StartInfo.WindowStyle = ProcessWindowStyle.Hidden;
                process.StartInfo.CreateNoWindow = true;

                if (!ProcessHelper.IsUserAdministrator())
                {
                    process.StartInfo.UseShellExecute = true;
                    process.StartInfo.Verb = "runas";
                }
                else
                {
                    process.StartInfo.UseShellExecute = false;
                }

                process.Start();
                if (!process.WaitForExit(30000))
                {
                    try { process.Kill(entireProcessTree: true); } catch { }
                    Logger.WriteLine($"{verb} dGPU: timeout");
                    return false;
                }

                Logger.WriteLine($"{verb} dGPU: exit code {process.ExitCode}");
                return process.ExitCode == 0;
            }
            catch (Exception ex)
            {
                // Thrown e.g. when the user cancels the UAC prompt
                Logger.WriteLine($"{verb} dGPU failed: {ex.Message}");
                return false;
            }
            finally
            {
                // Reconnect sensors if the dGPU is (still) on
                if (enable || GetStatus() == true) HardwareControl.RecreateGpuControlWithDelay(3);
            }
        }
    }
}

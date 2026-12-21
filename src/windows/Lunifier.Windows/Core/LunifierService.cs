using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using Lunifier.Windows.Config;

namespace Lunifier.Windows.Core
{
    public class LunifierService
    {
        public AppConfig Config { get; private set; }
        public HidppEngine Hidpp { get; } = new();
        public EdgeDetector? Detector { get; private set; }
        public BluetoothPeer? BtPeer { get; private set; }

        public bool IsRunning { get; private set; }

        public event Action<bool>? StateChanged;

        private readonly object _switchGate = new();
        private volatile bool _isSwitchingActive;

        public LunifierService(AppConfig? config = null)
        {
            Config = config ?? AppConfig.Load();
            SetupSubsystems();
        }

        public void ReloadConfig(AppConfig config)
        {
            Config = config;
            SetupSubsystems();
        }

        private void SetupSubsystems()
        {
            Hidpp.ConnectionSupport = Config.ConnectionSupport;

            if (Detector != null)
            {
                Detector.Stop();
                Detector = null;
            }

            Detector = new EdgeDetector(Config, OnEdgeTriggered);

            if (BtPeer != null)
            {
                BtPeer.Stop();
                BtPeer = null;
            }

            if (!App.IsNoBtSync)
            {
                BtPeer = new BluetoothPeer(Config.HostName, Config.BtPeerAddress, Config.BtRfcommPort)
                {
                    LocalChannel = Config.MyChannel,
                    Movement = () => Detector?.LastMovement ?? 0,
                    OnSwitchReceived = OnIncomingSwitch,
                    OnPeerStatusChanged = connected =>
                    {
                        AppLogger.Log("Lunifier", $"Partner host Bluetooth link: {(connected ? "CONNECTED" : "DISCONNECTED")}");
                    },
                    IsMouseActiveFunc = () => Detector?.IsCursorMoving() ?? false
                };
            }

            // Warm up device cache in background
            Task.Run(() => Hidpp.ScanDevices(Config.Devices, forceRescan: true, connectionSupport: Config.ConnectionSupport));
        }

        public void Start()
        {
            if (IsRunning) return;
            IsRunning = true;

            Detector?.Start();
            if (!App.IsNoBtSync && Config.BtP2pEnabled && !string.IsNullOrEmpty(Config.BtPeerAddress))
            {
                BtPeer?.Start();
            }

            AppLogger.Log("Lunifier", "==================================================");
            AppLogger.Log("Lunifier", " Lunifier Windows Service Running");
            AppLogger.Log("Lunifier", $" Host: {Config.HostName} (Channel {Config.MyChannel})");
            AppLogger.Log("Lunifier", $" Active Border Zone: Central {Config.BorderActiveZonePct}%");
            AppLogger.Log("Lunifier", $" Knock Mode: {(Config.KnockEnabled ? $"ENABLED ({Config.KnockTimeoutMs}ms)" : "DISABLED")}");
            AppLogger.Log("Lunifier", "==================================================");

            StateChanged?.Invoke(true);
        }

        public void Stop()
        {
            if (!IsRunning) return;
            IsRunning = false;

            Detector?.Stop();
            BtPeer?.Stop();

            AppLogger.Log("Lunifier", "Lunifier Windows Service Stopped.");
            StateChanged?.Invoke(false);
        }

        public static bool CanRequestHandoff(IReadOnlyDictionary<string, SwitchResult> results) =>
            results.Count > 0 && results.Values.All(r => r == SwitchResult.Sent);

        private void OnEdgeTriggered(string edge, int x, int y, double ratio, string monitorId, int targetChannel)
        {
            if (_isSwitchingActive)
            {
                AppLogger.LogDebug("Lunifier", "Switch already in progress; dropping duplicate edge trigger.");
                return;
            }

            _isSwitchingActive = true;

            AppLogger.Log("Lunifier", $">>> SCREEN BORDER REACHED: '{edge.ToUpperInvariant()}' on Monitor {monitorId} at ({x}, {y}) (Ratio: {ratio:F2}) <<<");

            // Step cursor inward immediately and arm return guard to prevent border loop
            const int stepBack = 60;
            int newX = x;
            int newY = y;
            switch (edge.ToLowerInvariant())
            {
                case "right": newX = x - stepBack; break;
                case "left": newX = x + stepBack; break;
                case "top": newY = y + stepBack; break;
                case "bottom": newY = y - stepBack; break;
            }

            CursorHelper.SetPosition(newX, newY);
            Detector?.NotifySwitchedOut(edge, newX, newY);
            AppLogger.Log("Lunifier", $"Repositioned cursor {stepBack}px inward to ({newX}, {newY}) and armed return guard.");

            AppLogger.Log("Lunifier", $"Instantly switching devices to Channel {targetChannel} (Support: {Config.ConnectionSupport})...");

            Task.Run(() =>
            {
                try
                {
                    lock (_switchGate)
                    {
                        var t0 = Stopwatch.GetTimestamp();
                        var results = Hidpp.SwitchAllToChannel(targetChannel, Config.Devices);
                        var elapsed = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;

                        AppLogger.Log("Lunifier", $"Hardware dispatch completed in {elapsed:F1}ms");
                        if (!CanRequestHandoff(results))
                        {
                            AppLogger.Log("Lunifier", "Incomplete switch. Skipping cursor and clipboard sync.");
                            return;
                        }
                        BtPeer?.ConfirmSwitch(targetChannel, edge, ratio,
                            () => Config.SyncClipboard ? ClipboardHelper.GetText() : null);
                    }
                }
                finally
                {
                    _isSwitchingActive = false;
                }
            });
        }

        private void OnIncomingSwitch(string partnerExitEdge, double ratio, string? clipboardText)
        {
            AppLogger.Log("Lunifier", $"<<< INCOMING TRANSFER from partner (Exit Edge: '{partnerExitEdge}', Ratio: {ratio:F2}) <<<");

            if (Config.SyncClipboard && !string.IsNullOrEmpty(clipboardText))
            {
                var ok = ClipboardHelper.SetText(clipboardText);
                AppLogger.Log("Lunifier", $"Updated local clipboard from partner: {(ok ? "OK" : "FAILED")}");
            }

            var bounds = MonitorManager.GetVirtualDesktopBounds(MonitorManager.GetMonitors());
            var entryEdge = Config.EntryEdge;
            if (string.IsNullOrEmpty(entryEdge))
            {
                entryEdge = partnerExitEdge.ToLowerInvariant() switch
                {
                    "right" => "left",
                    "left" => "right",
                    "top" => "bottom",
                    "bottom" => "top",
                    _ => "left"
                };
            }

            if (Config.SyncCursorPosition) CursorHelper.PositionAtEntry(entryEdge, ratio, bounds);
            Detector?.NotifySwitchedIn(entryEdge);
        }
    }
}

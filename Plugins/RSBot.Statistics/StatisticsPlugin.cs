using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RSBot.Core;
using RSBot.Core.Event;
using RSBot.Core.Plugins;
using RSBot.Statistics.Stats;

namespace RSBot.Statistics
{
    public class StatisticsPlugin : IPlugin, IWorkerStatisticsProvider
    {
        private readonly object _syncRoot = new();
        private StatisticsValue[] _values = Array.Empty<StatisticsValue>();
        private string _character = string.Empty;
        private int _level;
        private DateTimeOffset _capturedAt = DateTimeOffset.Now;
        private bool _botRunning;
        private bool _gameReady;

        public string InternalName => "RSBot.Statistics";

        public void Initialize()
        {
            CalculatorRegistry.Initialize();

            EventManager.SubscribeEvent("OnStartBot", OnStartBot);
            EventManager.SubscribeEvent("OnStopBot", OnStopBot);
            EventManager.SubscribeEvent("OnClock", OnClock);
            EventManager.SubscribeEvent("OnEnterGame", OnEnterGame);

            lock (_syncRoot)
            {
                UpdateSnapshotLocked();
            }
        }

        public void OnLoadCharacter() { }

        public StatisticsReport GetStatisticsReport()
        {
            lock (_syncRoot)
            {
                return new StatisticsReport
                {
                    BotRunning = _botRunning,
                    GameReady = _gameReady,
                    Character = _character,
                    Level = _level,
                    CapturedAt = _capturedAt,
                    Values = _values.Where(value => IsEnabled(value.Name)).ToArray(),
                };
            }
        }

        private static bool IsEnabled(string name)
        {
            var config = PlayerConfig.Profile?.Statistics;
            if (config == null || string.IsNullOrWhiteSpace(name))
                return true;

            return name switch
            {
                "SPPerHour" => config.SPPerHour,
                "ItemsPerHour" => config.ItemsPerHour,
                "KillsPerHour" => config.KillsPerHour,
                "GoldPerHour" => config.GoldPerHour,
                "EXPPerHour" => config.EXPPerHour,
                "SPGained" => config.SPGained,
                "ItemsPicked" => config.ItemsPicked,
                "LevelUps" => config.LevelUps,
                "Kills" => config.Kills,
                "GoldGained" => config.GoldGained,
                "EXPGained" => config.EXPGained,
                "Deaths" => config.Deaths,
                "BottingTime" => config.BottingTime,
                _ => true,
            };
        }

        private void OnStartBot()
        {
            lock (_syncRoot)
            {
                foreach (var calculator in CalculatorRegistry.Calculators)
                {
                    try
                    {
                        calculator.Reset();
                    }
                    catch (Exception exception)
                    {
                        Log.Debug($"[Statistics] Could not reset '{calculator.Name}': {exception.Message}");
                    }
                }

                UpdateSnapshotLocked();
            }
        }

        private void OnStopBot()
        {
            lock (_syncRoot)
            {
                UpdateSnapshotLocked();
            }
        }

        private void OnEnterGame()
        {
            lock (_syncRoot)
            {
                UpdateSnapshotLocked();
            }
        }

        private void OnClock()
        {
            lock (_syncRoot)
            {
                UpdateSnapshotLocked();
            }
        }

        private void UpdateSnapshotLocked()
        {
            var values = new List<StatisticsValue>(CalculatorRegistry.Calculators.Count);
            foreach (var calculator in CalculatorRegistry.Calculators)
            {
                object rawValue;
                try
                {
                    rawValue = calculator.GetValue();
                }
                catch (Exception exception)
                {
                    Log.Debug($"[Statistics] Could not read '{calculator.Name}': {exception.Message}");
                    rawValue = null;
                }

                string formattedValue;
                try
                {
                    formattedValue =
                        rawValue == null
                            ? string.Empty
                            : string.Format(CultureInfo.InvariantCulture, calculator.ValueFormat, rawValue);
                }
                catch
                {
                    formattedValue = Convert.ToString(rawValue, CultureInfo.InvariantCulture) ?? string.Empty;
                }

                values.Add(
                    new StatisticsValue
                    {
                        Name = calculator.Name,
                        Label = calculator.Label,
                        Group = calculator.Group.ToString(),
                        Value = formattedValue,
                        ValueFormat = calculator.ValueFormat,
                        UpdateType = calculator.UpdateType.ToString(),
                    }
                );
            }

            _values = values.ToArray();
            _gameReady = Game.Ready;
            _botRunning = Kernel.Bot?.Running == true;
            _character = _gameReady && Game.Player != null ? Game.Player.Name ?? string.Empty : string.Empty;
            _level = _gameReady && Game.Player != null ? Game.Player.Level : 0;
            _capturedAt = DateTimeOffset.Now;
        }
    }
}

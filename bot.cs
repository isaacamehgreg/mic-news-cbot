using System;
using System.IO;
using cAlgo.API;
using cAlgo.API.Internals;

namespace cAlgo
{
    [Robot(TimeZone = TimeZones.UTC, AccessRights = AccessRights.FullAccess)]
    public class JsonSignalBot : Robot
    {
        [Parameter("File Path", DefaultValue = "C:\\Users\\Lenovo\\Documents\\projects\\bot.json")]
        public string FilePath { get; set; }

        [Parameter("Quantity (Lots)", DefaultValue = 0.01)]
        public double Quantity { get; set; }

        [Parameter("Stop Loss (Pips)", DefaultValue = 10)]
        public double StopLossPips { get; set; }

        [Parameter("Take Profit (Pips)", DefaultValue = 20)]
        public double TakeProfitPips { get; set; }

        [Parameter("Trailing Trigger (Pips)", DefaultValue = 5)]
        public double TrailingTrigger { get; set; }

        [Parameter("Trailing Step (Pips)", DefaultValue = 2)]
        public double TrailingStep { get; set; }

        protected override void OnStart()
        {
            // Initial check on start
            CheckFileAndTrade();
            
            // Start a timer to check the file every 1 second
            Timer.Start(1);
        }

        protected override void OnTimer()
        {
            CheckFileAndTrade();
        }

        protected override void OnTick()
        {
            ManageTrailingStops();
        }

        private void CheckFileAndTrade()
        {
            if (!File.Exists(FilePath)) return;

            try
            {
                string content = File.ReadAllText(FilePath).ToLower();
                TradeType? type = null;

                // Simple JSON parsing
                if (content.Contains("\"buy\"")) type = TradeType.Buy;
                else if (content.Contains("\"sell\"")) type = TradeType.Sell;

                if (type.HasValue)
                {
                    var volume = Symbol.QuantityToVolumeInUnits(Quantity);
                    var result = ExecuteMarketOrder(type.Value, SymbolName, volume, "JsonBot", StopLossPips, TakeProfitPips);

                    if (result.IsSuccessful)
                    {
                        Print("Trade {0} entered. Deleting file...", type.Value);
                        File.Delete(FilePath);
                    }
                }
            }
            catch (Exception ex)
            {
                Print("Error: " + ex.Message);
            }
        }

        private void ManageTrailingStops()
        {
            foreach (var position in Positions.FindAll("JsonBot", SymbolName))
            {
                if (position.TradeType == TradeType.Buy)
                {
                    double distance = (Symbol.Bid - position.EntryPrice) / Symbol.PipSize;

                    // If price has moved in profit by TrailingTrigger amount
                    if (distance >= TrailingTrigger)
                    {
                        double newStopLoss = Symbol.Bid - (TrailingStep * Symbol.PipSize);
                        
                        // Only move Stop Loss UP (towards profit)
                        if (position.StopLoss == null || newStopLoss > position.StopLoss)
                        {
                            // FIX: Added 'false' as the 4th parameter to solve the Obsolete warning
                            ModifyPosition(position, newStopLoss, position.TakeProfit, false);
                        }
                    }
                }
                else // Sell Position
                {
                    double distance = (position.EntryPrice - Symbol.Ask) / Symbol.PipSize;

                    if (distance >= TrailingTrigger)
                    {
                        double newStopLoss = Symbol.Ask + (TrailingStep * Symbol.PipSize);
                        
                        // Only move Stop Loss DOWN (towards profit)
                        if (position.StopLoss == null || newStopLoss < position.StopLoss)
                        {
                            // FIX: Added 'false' as the 4th parameter to solve the Obsolete warning
                            ModifyPosition(position, newStopLoss, position.TakeProfit, false);
                        }
                    }
                }
            }
        }
    }
}
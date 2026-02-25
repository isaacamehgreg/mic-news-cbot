using System;
using System.IO;
using System.Linq;
using cAlgo.API;
using cAlgo.API.Internals;
using cAlgo.API.Indicators;

namespace cAlgo
{
    [Robot(TimeZone = TimeZones.UTC, AccessRights = AccessRights.FullAccess)]
    public class JsonSignalBot : Robot
    {
        // --- User Parameters ---
        [Parameter("File Path", Group = "File Settings", DefaultValue = "C:\\Users\\Lenovo\\Documents\\projects\\mic_scrape_news_result\\news_result.json")]
        public string FilePath { get; set; }

        [Parameter("Quantity (Lots)", Group = "Trade Settings", DefaultValue = 0.01)]
        public double Quantity { get; set; }

        [Parameter("Stop Loss (Pips)", Group = "Trade Settings", DefaultValue = 10)]
        public double StopLossPips { get; set; }

        [Parameter("Take Profit (Pips)", Group = "Trade Settings", DefaultValue = 20)]
        public double TakeProfitPips { get; set; }

        [Parameter("Pump/Dump Threshold (Pips)", Group = "Volatility", DefaultValue = 10, MinValue = 1, Description = "If current candle body is larger than this, it is a Pump/Dump")]
        public double PumpThresholdPips { get; set; }

        [Parameter("Retracement Required (Pips)", Group = "Volatility", DefaultValue = 2, MinValue = 0.1, Description = "Price must retrace this many pips before entering")]
        public double RetracementPips { get; set; }

        [Parameter("Wait Timeout (Seconds)", Group = "Volatility", DefaultValue = 2, MinValue = 1, Description = "Cancel trade if retracement doesn't happen within this time")]
        public int TimeoutSeconds { get; set; }

        [Parameter("Trailing Trigger (Pips)", Group = "Trailing Stop", DefaultValue = 5)]
        public double TrailingTrigger { get; set; }

        [Parameter("Trailing Step (Pips)", Group = "Trailing Stop", DefaultValue = 2)]
        public double TrailingStep { get; set; }

        // --- State Variables ---
        private bool _isSignalProcessing; // The requested Boolean field
        private TradeType? _pendingTradeType;
        private DateTime _signalDetectionTime;
        private double _priceAtDetection;
        
        protected override void OnStart()
        {
            _isSignalProcessing = false;
            // Start a fast timer for file checking
            Timer.Start(1); 
        }

        protected override void OnTimer()
        {
            // Only look for a new file if we aren't currently working on a signal
            if (!_isSignalProcessing)
            {
                CheckForFile();
            }
        }

        protected override void OnTick()
        {
            // 1. Manage Trailing Stops for existing positions
            ManageTrailingStops();

            // 2. Handle Retracement Logic if a signal is pending
            if (_isSignalProcessing && _pendingTradeType.HasValue)
            {
                ProcessPendingSignal();
            }
        }

        private void CheckForFile()
        {
            if (!File.Exists(FilePath)) return;

            try
            {
                // Lock the process so we don't read again until finished
                _isSignalProcessing = true;

                string content = File.ReadAllText(FilePath).ToLower();
                
                if (content.Contains("\"buy\""))
                {
                    InitiatePendingTrade(TradeType.Buy);
                }
                else if (content.Contains("\"sell\""))
                {
                    InitiatePendingTrade(TradeType.Sell);
                }
                else
                {
                    // Invalid content, delete file and reset
                    Print("Invalid JSON content. Deleting.");
                    DeleteFileAndReset();
                }
            }
            catch (Exception ex)
            {
                Print("File Read Error: " + ex.Message);
                _isSignalProcessing = false; // Release lock on error
            }
        }

        private void InitiatePendingTrade(TradeType type)
        {
            _pendingTradeType = type;
            _signalDetectionTime = Server.Time;
            
            // Capture price at the moment of detection
            _priceAtDetection = (type == TradeType.Buy) ? Symbol.Ask : Symbol.Bid;

            // Check for Pump (Green Candle) or Dump (Red Candle)
            double openPrice = Bars.Last(0).Open;
            double closePrice = Bars.Last(0).Close; // Current price effectively
            double moveSizePips = Math.Abs(closePrice - openPrice) / Symbol.PipSize;

            bool isPump = (closePrice > openPrice) && (moveSizePips >= PumpThresholdPips);
            bool isDump = (closePrice < openPrice) && (moveSizePips >= PumpThresholdPips);

            Print("Signal: {0} | Volatility: {1} pips | Pump: {2} | Dump: {3}", type, moveSizePips, isPump, isDump);
            Print("Waiting for retracement of {0} pips...", RetracementPips);
        }

        private void ProcessPendingSignal()
        {
            // Calculate time elapsed
            TimeSpan elapsed = Server.Time - _signalDetectionTime;

            // 1. CHECK TIMEOUT (User requested 2 seconds)
            if (elapsed.TotalSeconds > TimeoutSeconds)
            {
                Print("Timeout! {0} seconds passed without retracement. Deleting file.", TimeoutSeconds);
                DeleteFileAndReset();
                return;
            }

            // 2. CHECK RETRACEMENT
            bool entryConditionMet = false;
            double entryPrice = 0;

            if (_pendingTradeType == TradeType.Buy)
            {
                // Current Ask needs to be LOWER than Detection Price by RetracementPips
                // (Buying the dip)
                double targetPrice = _priceAtDetection - (RetracementPips * Symbol.PipSize);
                if (Symbol.Ask <= targetPrice)
                {
                    entryConditionMet = true;
                    entryPrice = Symbol.Ask;
                }
            }
            else // Sell
            {
                // Current Bid needs to be HIGHER than Detection Price by RetracementPips
                // (Selling the rally)
                double targetPrice = _priceAtDetection + (RetracementPips * Symbol.PipSize);
                if (Symbol.Bid >= targetPrice)
                {
                    entryConditionMet = true;
                    entryPrice = Symbol.Bid;
                }
            }

            // 3. EXECUTE IF MET
            if (entryConditionMet)
            {
                ExecuteTrade(_pendingTradeType.Value);
            }
        }

        private void ExecuteTrade(TradeType type)
        {
            var volume = Symbol.QuantityToVolumeInUnits(Quantity);
            var result = ExecuteMarketOrder(type, SymbolName, volume, "JsonBot", StopLossPips, TakeProfitPips);

            if (result.IsSuccessful)
            {
                Print("Retracement hit. Executed {0}.", type);
            }
            else
            {
                Print("Execution failed: {0}", result.Error);
            }

            // Regardless of success/fail, we delete the file and reset after the attempt
            DeleteFileAndReset();
        }

        private void DeleteFileAndReset()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    File.Delete(FilePath);
                    Print("File deleted.");
                }
            }
            catch (Exception ex)
            {
                Print("Error deleting file: " + ex.Message);
            }
            finally
            {
                // RESET THE BOOLEAN FIELDS
                _pendingTradeType = null;
                _isSignalProcessing = false; // Set back to false as requested
            }
        }

        private void ManageTrailingStops()
        {
            var positions = Positions.FindAll("JsonBot", SymbolName);
            foreach (var position in positions)
            {
                if (position.TradeType == TradeType.Buy)
                {
                    double distance = (Symbol.Bid - position.EntryPrice) / Symbol.PipSize;
                    if (distance >= TrailingTrigger)
                    {
                        double newStopLoss = Symbol.Bid - (TrailingStep * Symbol.PipSize);
                        if (position.StopLoss == null || newStopLoss > position.StopLoss)
                        {
                            ModifyPosition(position, newStopLoss, position.TakeProfit, false);
                        }
                    }
                }
                else // Sell
                {
                    double distance = (position.EntryPrice - Symbol.Ask) / Symbol.PipSize;
                    if (distance >= TrailingTrigger)
                    {
                        double newStopLoss = Symbol.Ask + (TrailingStep * Symbol.PipSize);
                        if (position.StopLoss == null || newStopLoss < position.StopLoss)
                        {
                            ModifyPosition(position, newStopLoss, position.TakeProfit, false);
                        }
                    }
                }
            }
        }
    }
}
using System;

namespace DeepSeekQuotaBar
{
    internal enum DataHealth
    {
        Live,
        Stale,
        BalanceOnly,
        Error
    }

    internal sealed class QuotaSnapshot
    {
        public decimal? Balance;
        public bool BalanceAvailable;
        public decimal? TodayCost;
        public decimal? MonthCost;
        public string BalanceCurrency = "CNY";
        public string CostCurrency = "CNY";
        public DateTime UpdatedAt = DateTime.MinValue;
        public DateTime LastAttemptAt = DateTime.MinValue;
        public DataHealth Health = DataHealth.Error;
        public string Message = "正在连接 DeepSeek";
    }

    internal sealed class BalanceReading
    {
        public decimal Amount;
        public string Currency;
        public bool Available;
    }

    internal sealed class CostReading
    {
        public decimal Amount;
        public string Currency;
        public long Start;
        public long End;
    }

    internal sealed class QuotaException : Exception
    {
        public readonly string Code;
        public QuotaException(string code, string message) : base(message) { Code = code; }
    }
}

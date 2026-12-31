using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace DeepSeekQuotaBar
{
    internal static class DeepSeekClient
    {
        private const string OfficialBalance = "https://api.deepseek.com/user/balance";
        private const string PlatformOrigin = "https://platform.deepseek.com";
        private static readonly HttpClient Http = CreateHttpClient();
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
        private static readonly long BeijingOffsetTicks = TimeSpan.FromHours(8).Ticks;

        private static HttpClient CreateHttpClient()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            ServicePointManager.Expect100Continue = false;
            HttpClient client = new HttpClient();
            client.Timeout = TimeSpan.FromSeconds(18);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("SideQuota/3.0");
            return client;
        }

        private static async Task<Dictionary<string, object>> GetJsonAsync(string url, string bearer, bool platform)
        {
            if (String.IsNullOrWhiteSpace(bearer)) throw new QuotaException("NO_CREDENTIAL", "缺少凭据");
            try
            {
                using (HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, url))
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
                    request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                    if (platform)
                    {
                        request.Headers.TryAddWithoutValidation("x-client-platform", "web");
                        request.Headers.Referrer = new Uri(PlatformOrigin + "/usage");
                    }
                    using (HttpResponseMessage response = await Http.SendAsync(request).ConfigureAwait(false))
                    {
                        string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        if (!response.IsSuccessStatusCode) throw new QuotaException("HTTP_" + (int)response.StatusCode, "DeepSeek 返回 HTTP " + (int)response.StatusCode);
                        Dictionary<string, object> parsed = Json.DeserializeObject(body) as Dictionary<string, object>;
                        if (parsed == null) throw new QuotaException("FORMAT", "响应格式无法识别");
                        return parsed;
                    }
                }
            }
            catch (QuotaException) { throw; }
            catch (TaskCanceledException) { throw new QuotaException("TIMEOUT", "连接 DeepSeek 超时"); }
            catch (HttpRequestException ex) { throw new QuotaException("NETWORK", "无法连接 DeepSeek：" + ex.Message); }
            catch (Exception ex) { throw new QuotaException("NETWORK", "读取 DeepSeek 数据失败：" + ex.Message); }
        }

        public static async Task<BalanceReading> GetOfficialBalanceAsync(string apiKey)
        {
            Dictionary<string, object> root = await GetJsonAsync(OfficialBalance, apiKey, false).ConfigureAwait(false);
            object availableObj;
            bool available = root.TryGetValue("is_available", out availableObj) && ToBool(availableObj);
            object[] infos = GetArray(root, "balance_infos");
            if (infos == null || infos.Length == 0) throw new QuotaException("FORMAT", "余额响应为空");

            Dictionary<string, object> chosen = null;
            foreach (object item in infos)
            {
                Dictionary<string, object> row = item as Dictionary<string, object>;
                if (row == null) continue;
                string currency = GetString(row, "currency");
                if (String.Equals(currency, "CNY", StringComparison.OrdinalIgnoreCase)) { chosen = row; break; }
                if (chosen == null) chosen = row;
            }
            if (chosen == null) throw new QuotaException("FORMAT", "余额币种无法识别");
            return new BalanceReading
            {
                Amount = GetDecimal(chosen, "total_balance"),
                Currency = GetString(chosen, "currency") ?? "CNY",
                Available = available
            };
        }

        public static async Task<BalanceReading> GetPlatformBalanceAsync(string token)
        {
            Dictionary<string, object> root = await GetJsonAsync(PlatformOrigin + "/api/v0/users/get_user_summary", token, true).ConfigureAwait(false);
            Dictionary<string, object> data = RequirePlatformData(root);
            decimal total = 0m;
            string currency = null;
            foreach (string key in new[] { "normal_wallets", "bonus_wallets" })
            {
                object[] wallets = GetArray(data, key);
                if (wallets == null) continue;
                foreach (object item in wallets)
                {
                    Dictionary<string, object> wallet = item as Dictionary<string, object>;
                    if (wallet == null) continue;
                    string c = GetString(wallet, "currency") ?? "CNY";
                    if (currency == null || String.Equals(c, "CNY", StringComparison.OrdinalIgnoreCase))
                    {
                        if (currency == null) { currency = c; total = 0m; }
                        if (String.Equals(c, currency, StringComparison.OrdinalIgnoreCase)) total += GetDecimal(wallet, "balance");
                    }
                }
            }
            if (currency == null) throw new QuotaException("FORMAT", "账户钱包为空");
            return new BalanceReading { Amount = total, Currency = currency, Available = true };
        }

        public static async Task<CostReading> GetCostAsync(string token, long start, long end)
        {
            string url = PlatformOrigin + "/api/v0/usage/by_api_key/cost?start=" + start.ToString(CultureInfo.InvariantCulture)
                + "&end=" + end.ToString(CultureInfo.InvariantCulture) + "&tz=28800";
            Dictionary<string, object> root = await GetJsonAsync(url, token, true).ConfigureAwait(false);
            Dictionary<string, object> data = RequirePlatformData(root);
            object[] blocks = GetArray(data, "data");
            if (blocks == null) throw new QuotaException("FORMAT", "消费响应为空");

            Dictionary<string, object> selected = null;
            foreach (object item in blocks)
            {
                Dictionary<string, object> block = item as Dictionary<string, object>;
                if (block == null) continue;
                string c = GetString(block, "currency") ?? "CNY";
                if (String.Equals(c, "CNY", StringComparison.OrdinalIgnoreCase)) { selected = block; break; }
                if (selected == null) selected = block;
            }
            if (selected == null) return new CostReading { Amount = 0m, Currency = "CNY", Start = start, End = end };

            decimal total = 0m;
            foreach (string collectionKey in new[] { "series", "function_series" })
            {
                object[] series = GetArray(selected, collectionKey);
                if (series == null) continue;
                foreach (object seriesObj in series)
                {
                    Dictionary<string, object> row = seriesObj as Dictionary<string, object>;
                    if (row == null) continue;
                    object[] buckets = GetArray(row, "buckets");
                    if (buckets == null) continue;
                    foreach (object bucketObj in buckets)
                    {
                        Dictionary<string, object> bucket = bucketObj as Dictionary<string, object>;
                        if (bucket == null || !bucket.ContainsKey("time") || !bucket.ContainsKey("cost")) continue;
                        long time = Convert.ToInt64(bucket["time"], CultureInfo.InvariantCulture);
                        if (time < start || time >= end) continue;
                        total += ParseDecimal(bucket["cost"]);
                    }
                }
            }
            return new CostReading
            {
                Amount = total,
                Currency = GetString(selected, "currency") ?? "CNY",
                Start = start,
                End = end
            };
        }

        public static void GetBeijingMonthToDate(out long todayStart, out long tomorrow, out long monthStart, out long nextMonth)
        {
            DateTime beijing = DateTime.UtcNow.AddTicks(BeijingOffsetTicks);
            DateTime today = new DateTime(beijing.Year, beijing.Month, beijing.Day, 0, 0, 0, DateTimeKind.Unspecified);
            DateTime first = new DateTime(beijing.Year, beijing.Month, 1, 0, 0, 0, DateTimeKind.Unspecified);
            todayStart = ToUnix(today);
            tomorrow = ToUnix(today.AddDays(1));
            monthStart = ToUnix(first);
            nextMonth = ToUnix(first.AddMonths(1));
        }

        private static long ToUnix(DateTime beijingWallClock)
        {
            return (beijingWallClock.Ticks - BeijingOffsetTicks - new DateTime(1970, 1, 1).Ticks) / TimeSpan.TicksPerSecond;
        }

        private static Dictionary<string, object> RequirePlatformData(Dictionary<string, object> root)
        {
            int code = root.ContainsKey("code") ? Convert.ToInt32(root["code"], CultureInfo.InvariantCulture) : -1;
            if (code == 40002 || code == 40003 || code == 401)
                throw new QuotaException("AUTH", "DeepSeek 账单会话已过期，请重新登录开放平台");
            if (code != 0) throw new QuotaException("PLATFORM_" + code, "DeepSeek 账单接口暂不可用（" + code + "）");
            Dictionary<string, object> data = GetDict(root, "data");
            if (data == null) throw new QuotaException("FORMAT", "账单响应缺少数据");
            if (data.ContainsKey("biz_code") && Convert.ToInt32(data["biz_code"], CultureInfo.InvariantCulture) != 0)
                throw new QuotaException("BIZ", "DeepSeek 账单请求未成功");
            Dictionary<string, object> biz = GetDict(data, "biz_data");
            if (biz == null) throw new QuotaException("FORMAT", "账单响应内容为空");
            return biz;
        }

        private static Dictionary<string, object> GetDict(Dictionary<string, object> parent, string key)
        {
            object value;
            if (parent == null || !parent.TryGetValue(key, out value)) return null;
            return value as Dictionary<string, object>;
        }

        private static object[] GetArray(Dictionary<string, object> parent, string key)
        {
            object value;
            if (parent == null || !parent.TryGetValue(key, out value)) return null;
            return value as object[];
        }

        private static string GetString(Dictionary<string, object> parent, string key)
        {
            object value;
            if (parent == null || !parent.TryGetValue(key, out value) || value == null) return null;
            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        private static decimal GetDecimal(Dictionary<string, object> parent, string key)
        {
            object value;
            if (parent == null || !parent.TryGetValue(key, out value)) throw new QuotaException("FORMAT", "缺少金额字段 " + key);
            return ParseDecimal(value);
        }

        private static decimal ParseDecimal(object value)
        {
            if (value == null) throw new QuotaException("FORMAT", "金额为空");
            decimal amount;
            if (!Decimal.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Number | NumberStyles.AllowExponent,
                CultureInfo.InvariantCulture, out amount))
                throw new QuotaException("FORMAT", "金额格式无法识别");
            return amount;
        }

        private static bool ToBool(object value)
        {
            if (value is bool) return (bool)value;
            return String.Equals(Convert.ToString(value, CultureInfo.InvariantCulture), "true", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool SelfTest()
        {
            try
            {
                Dictionary<string, object> official = Json.DeserializeObject("{\"is_available\":true,\"balance_infos\":[{\"currency\":\"CNY\",\"total_balance\":\"14.07\",\"granted_balance\":\"0.00\",\"topped_up_balance\":\"14.07\"}]}") as Dictionary<string, object>;
                object[] infos = GetArray(official, "balance_infos");
                if (infos == null || GetDecimal(infos[0] as Dictionary<string, object>, "total_balance") != 14.07m) return false;

                Dictionary<string, object> summary = Json.DeserializeObject("{\"code\":0,\"data\":{\"biz_code\":0,\"biz_data\":{\"normal_wallets\":[{\"currency\":\"CNY\",\"balance\":\"14.03\"}],\"bonus_wallets\":[{\"currency\":\"CNY\",\"balance\":\"0.10\"}]}}}") as Dictionary<string, object>;
                Dictionary<string, object> biz = RequirePlatformData(summary);
                decimal wallet = GetDecimal(GetArray(biz, "normal_wallets")[0] as Dictionary<string, object>, "balance") + GetDecimal(GetArray(biz, "bonus_wallets")[0] as Dictionary<string, object>, "balance");
                if (wallet != 14.13m) return false;

                Dictionary<string, object> costs = Json.DeserializeObject("{\"code\":0,\"data\":{\"biz_code\":0,\"biz_data\":{\"data\":[{\"currency\":\"CNY\",\"series\":[{\"buckets\":[{\"time\":100,\"cost\":\"1.00\"},{\"time\":200,\"cost\":\"2.00\"}]}],\"function_series\":[{\"buckets\":[{\"time\":100,\"cost\":\"0.25\"}]}]}]}}}") as Dictionary<string, object>;
                Dictionary<string, object> costBiz = RequirePlatformData(costs);
                Dictionary<string, object> block = GetArray(costBiz, "data")[0] as Dictionary<string, object>;
                // Exercise bucket parsing directly; 100 is kept and 200 is outside the half-open interval.
                object[] buckets = GetArray(GetArray(block, "series")[0] as Dictionary<string, object>, "buckets");
                decimal kept = 0m;
                foreach (object b in buckets)
                {
                    Dictionary<string, object> row = b as Dictionary<string, object>;
                    long t = Convert.ToInt64(row["time"], CultureInfo.InvariantCulture);
                    if (t >= 100 && t < 200) kept += ParseDecimal(row["cost"]);
                }
                if (kept != 1.00m) return false;

                long a, bnd, c, d;
                GetBeijingMonthToDate(out a, out bnd, out c, out d);
                return bnd - a == 86400 && c <= a && d > a;
            }
            catch { return false; }
        }
    }
}

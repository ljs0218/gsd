using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GsdFormat
{
    /// <summary>값 트리를 JSON 글로 (살펴보기·시험용). 수는 JS 의 <c>String(n)</c> 처럼 쓴다.</summary>
    internal static class JsonText
    {
        public static string Write(object tree, bool indent)
        {
            var sb = new StringBuilder();
            WriteValue(sb, tree, indent, 0);
            return sb.ToString();
        }

        static void NewLine(StringBuilder sb, bool indent, int depth)
        {
            if (!indent) return;
            sb.Append('\n');
            sb.Append(' ', depth * 2);
        }

        static void WriteValue(StringBuilder sb, object v, bool indent, int depth)
        {
            if (v == null)
            {
                sb.Append("null");
                return;
            }
            string s = v as string;
            if (s != null)
            {
                sb.Append(Quote(s));
                return;
            }
            if (v is bool)
            {
                sb.Append((bool)v ? "true" : "false");
                return;
            }
            if (IsNumber(v))
            {
                double d = Convert.ToDouble(v, CultureInfo.InvariantCulture);
                if (double.IsNaN(d) || double.IsInfinity(d)) sb.Append("null"); // JSON.stringify 처럼
                else sb.Append(NumberText(v));
                return;
            }
            var dict = v as IDictionary<string, object>;
            if (dict != null)
            {
                if (dict.Count == 0)
                {
                    sb.Append("{}");
                    return;
                }
                sb.Append('{');
                bool first = true;
                foreach (KeyValuePair<string, object> kv in dict)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    NewLine(sb, indent, depth + 1);
                    sb.Append(Quote(kv.Key));
                    sb.Append(indent ? ": " : ":");
                    WriteValue(sb, kv.Value, indent, depth + 1);
                }
                NewLine(sb, indent, depth);
                sb.Append('}');
                return;
            }
            var list = v as IList;
            if (list != null)
            {
                if (list.Count == 0)
                {
                    sb.Append("[]");
                    return;
                }
                sb.Append('[');
                for (int i = 0; i < list.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    NewLine(sb, indent, depth + 1);
                    WriteValue(sb, list[i], indent, depth + 1);
                }
                NewLine(sb, indent, depth);
                sb.Append(']');
                return;
            }
            throw new ArgumentException("JSON 으로 쓸 수 없는 값: " + v.GetType().FullName);
        }

        static bool IsNumber(object v)
        {
            return v is long || v is int || v is double || v is float || v is short || v is byte
                || v is sbyte || v is ushort || v is uint || v is ulong || v is decimal;
        }

        /// <summary>JSON.stringify 와 같은 따옴표 글 (짝 없는 서로게이트도 \uXXXX 로).</summary>
        public static string Quote(string s)
        {
            var sb = new StringBuilder(s.Length + 2);
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        bool lone = false;
                        if (char.IsHighSurrogate(ch)) lone = !(i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]));
                        else if (char.IsLowSurrogate(ch)) lone = !(i > 0 && char.IsHighSurrogate(s[i - 1]));
                        if (ch < 0x20 || lone) sb.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(ch);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        /// <summary>JS 의 <c>String(v)</c> — 시트 줄 키 글에 쓴다.</summary>
        public static string JsString(object v)
        {
            if (v == null) return "null";
            string s = v as string;
            if (s != null) return s;
            if (v is bool) return (bool)v ? "true" : "false";
            if (IsNumber(v)) return NumberText(v);
            if (v is IDictionary<string, object>) return "[object Object]";
            var list = v as IList;
            if (list != null)
            {
                // Array.prototype.join: null 은 빈 글
                var sb = new StringBuilder();
                for (int i = 0; i < list.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    if (list[i] != null) sb.Append(JsString(list[i]));
                }
                return sb.ToString();
            }
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        static string NumberText(object v)
        {
            if (v is long) return ((long)v).ToString(CultureInfo.InvariantCulture);
            if (v is int) return ((int)v).ToString(CultureInfo.InvariantCulture);
            if (v is ulong) return ((ulong)v).ToString(CultureInfo.InvariantCulture);
            return JsNumber(Convert.ToDouble(v, CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// JS 의 Number.prototype.toString() 과 같은 글. 가장 짧은 되읽기 자릿수는 "R" 서식에서 얻는다
        /// (.NET Core 3.0+ 는 가장 짧은 글을 준다).
        /// </summary>
        public static string JsNumber(double d)
        {
            if (double.IsNaN(d)) return "NaN";
            if (double.IsPositiveInfinity(d)) return "Infinity";
            if (double.IsNegativeInfinity(d)) return "-Infinity";
            if (d == 0) return "0";
            string r = d.ToString("R", CultureInfo.InvariantCulture);
            bool neg = r[0] == '-';
            if (neg) r = r.Substring(1);
            int exp = 0;
            int ei = r.IndexOfAny(new[] { 'E', 'e' });
            if (ei >= 0)
            {
                exp = int.Parse(r.Substring(ei + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
                r = r.Substring(0, ei);
            }
            int dot = r.IndexOf('.');
            string intPart = dot >= 0 ? r.Substring(0, dot) : r;
            string fracPart = dot >= 0 ? r.Substring(dot + 1) : "";
            string digits = intPart + fracPart;
            // 값 = 0.digits × 10^n
            int n = intPart.Length + exp;
            int lead = 0;
            while (lead < digits.Length - 1 && digits[lead] == '0') lead++;
            digits = digits.Substring(lead);
            n -= lead;
            digits = digits.TrimEnd('0');
            if (digits.Length == 0) return "0";
            int k = digits.Length;
            var sb = new StringBuilder();
            if (neg) sb.Append('-');
            if (k <= n && n <= 21)
            {
                sb.Append(digits).Append('0', n - k);
            }
            else if (0 < n && n <= 21)
            {
                sb.Append(digits, 0, n).Append('.').Append(digits, n, k - n);
            }
            else if (-6 < n && n <= 0)
            {
                sb.Append("0.").Append('0', -n).Append(digits);
            }
            else
            {
                int e = n - 1;
                sb.Append(digits[0]);
                if (k > 1) sb.Append('.').Append(digits, 1, k - 1);
                sb.Append('e').Append(e >= 0 ? '+' : '-').Append(Math.Abs(e).ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }
    }
}

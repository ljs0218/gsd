// GSD 읽기 파서. 명세는 SPEC.md, 기준 구현은 packages/core/src/gsd.ts (이 파일은 그 parseGsd 를 옮긴 것).
// 쓰기는 없다 (정규 출력은 TS 에만). C# 9 / .NET Standard 2.1 안에서만 쓴다 (Unity 가 소스로 컴파일한다).
//
// 값 트리: Dictionary<string, object> (키는 글에 적힌 차례 — 지우지 않으므로 Dictionary 의 넣은 차례가 유지된다),
// List<object>, string, long (정수), double (정수가 아닌 수), bool, null.
// 수는 JS 의 수처럼 읽는다: num·any 칸의 소수·지수 글이어도 값이 안전 범위(±2^53-1)의 정수면 long (1.0 → 1, 1e3 → 1000).
// 그래서 같은 글을 TS 로 읽어 JSON 으로 낸 것과 같은 트리가 된다 (Rust 읽기와 같은 규칙).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GsdFormat
{
    internal enum Kind { Int, Num, Str, Bool, Any, List, Rec, Named, Sum }

    internal sealed class GType
    {
        public Kind K;
        public GType Of;                    // List
        public List<Field> Fields;          // Rec
        public string Name;                 // Named
        public List<List<Field>> Variants;  // Sum

        public static readonly GType Int = new GType { K = Kind.Int };
        public static readonly GType Num = new GType { K = Kind.Num };
        public static readonly GType Str = new GType { K = Kind.Str };
        public static readonly GType Bool = new GType { K = Kind.Bool };
        public static readonly GType Any = new GType { K = Kind.Any };
    }

    internal sealed class Field
    {
        public string Name;
        public GType Type;
        public bool Optional;
    }

    internal sealed class Column
    {
        public List<string> Path;
        public GType Type;
        public bool Optional;
    }

    internal struct Ctx
    {
        public bool Nested;
        public bool Ws;

        public Ctx(bool nested, bool ws)
        {
            Nested = nested;
            Ws = ws;
        }

        public static readonly Ctx Top = new Ctx(false, false);
        public static readonly Ctx NestedCtx = new Ctx(true, false);
    }

    /// <summary>줄 하나를 읽는 커서. 칸 위치는 UTF-16 글자 단위 (TS 와 같다).</summary>
    internal sealed class Cur
    {
        public readonly string S;
        public readonly int Line;
        public int I;

        public Cur(string s, int line)
        {
            S = s;
            Line = line;
            I = 0;
        }

        public bool Eol { get { return I >= S.Length; } }

        /// <summary>지금 글자, 줄 끝이면 -1.</summary>
        public int P { get { return I < S.Length ? S[I] : -1; } }

        public int At(int k)
        {
            int j = I + k;
            return j >= 0 && j < S.Length ? S[j] : -1;
        }

        public int CharAt(int j)
        {
            return j >= 0 && j < S.Length ? S[j] : -1;
        }

        public void Skip()
        {
            while (I < S.Length && Chars.IsSp(S[I])) I++;
        }

        public GsdException Fail(string msg)
        {
            return new GsdException(Line, I + 1, msg);
        }

        public GsdException FailAt(string msg, int at)
        {
            return new GsdException(Line, at + 1, msg);
        }

        public void Expect(char ch)
        {
            if (P != ch) throw Fail("`" + ch + "` 가 와야 한다");
            I++;
        }

        public bool StartsWith(string w)
        {
            return I + w.Length <= S.Length && string.CompareOrdinal(S, I, w, 0, w.Length) == 0;
        }
    }

    internal static class Chars
    {
        public const long Safe = 9007199254740991L;

        public static bool IsSp(int c)
        {
            return c == ' ' || c == '\t';
        }

        /// <summary>JS 정규식의 <c>\s</c> 와 같은 공백 (String.prototype.trim 이 자르는 글자).</summary>
        public static bool IsJsWs(int c)
        {
            switch (c)
            {
                case 0x09: case 0x0A: case 0x0B: case 0x0C: case 0x0D: case 0x20:
                case 0xA0: case 0x1680: case 0x2028: case 0x2029:
                case 0x202F: case 0x205F: case 0x3000: case 0xFEFF:
                    return true;
                default:
                    return c >= 0x2000 && c <= 0x200A;
            }
        }

        public static bool KeyBad(int c)
        {
            return IsJsWs(c) || "=;{}[]\"|:.#@~()?,\\".IndexOf((char)c) >= 0;
        }

        public static bool TypeWordBad(int c)
        {
            return IsJsWs(c) || "()[]{}:?|=\",".IndexOf((char)c) >= 0;
        }

        public static bool IsDigit(int c)
        {
            return c >= '0' && c <= '9';
        }

        public static string TrimJs(string s)
        {
            int a = 0, b = s.Length;
            while (a < b && IsJsWs(s[a])) a++;
            while (b > a && IsJsWs(s[b - 1])) b--;
            return s.Substring(a, b - a);
        }

        public static string TrimStartJs(string s)
        {
            int a = 0;
            while (a < s.Length && IsJsWs(s[a])) a++;
            return a == 0 ? s : s.Substring(a);
        }

        public static bool IsBlank(string l)
        {
            for (int i = 0; i < l.Length; i++)
                if (!IsSp(l[i])) return false;
            return true;
        }

        public static bool IsComment(string l)
        {
            return TrimStartJs(l).StartsWith("#", StringComparison.Ordinal);
        }

        public static bool StartsBlock(string l)
        {
            return TrimStartJs(l).StartsWith("@", StringComparison.Ordinal);
        }

        static bool IsBareKey(string s)
        {
            if (s.Length == 0) return false;
            for (int i = 0; i < s.Length; i++)
                if (KeyBad(s[i])) return false;
            return true;
        }

        public static string KeyText(string s)
        {
            return IsBareKey(s) ? s : JsonText.Quote(s);
        }

        public static string PathText(List<string> p)
        {
            if (p.Count == 0) return ".";
            var sb = new StringBuilder();
            for (int i = 0; i < p.Count; i++)
            {
                if (i > 0) sb.Append('.');
                sb.Append(KeyText(p[i]));
            }
            return sb.ToString();
        }

        public static bool PathEq(List<string> a, List<string> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (a[i] != b[i]) return false;
            return true;
        }
    }

    internal sealed class GsdParser
    {
        // ───────── 글·이름·경로 ─────────

        static string ReadQuoted(Cur c)
        {
            int st = c.I;
            c.I++;
            var o = new StringBuilder();
            for (;;)
            {
                if (c.Eol) throw c.FailAt("닫는 따옴표가 없다", st);
                char ch = c.S[c.I];
                if (ch == '"')
                {
                    c.I++;
                    return o.ToString();
                }
                if (ch == '\\')
                {
                    int e = c.At(1);
                    if (e == '"' || e == '\\' || e == '/') o.Append((char)e);
                    else if (e == 'n') o.Append('\n');
                    else if (e == 'r') o.Append('\r');
                    else if (e == 't') o.Append('\t');
                    else if (e == 'u')
                    {
                        int v = 0;
                        for (int k = 0; k < 4; k++)
                        {
                            int h = HexVal(c.At(2 + k));
                            if (h < 0) throw c.Fail("\\u 뒤에 16진수 네 자리가 와야 한다");
                            v = v * 16 + h;
                        }
                        // C# 글은 UTF-16 이라 서로게이트도 TS 처럼 그대로 담는다
                        o.Append((char)v);
                        c.I += 4;
                    }
                    else throw c.Fail("모르는 이스케이프 (\\\" \\\\ \\n \\r \\t \\uXXXX 만)");
                    c.I += 2;
                    continue;
                }
                o.Append(ch);
                c.I++;
            }
        }

        static int HexVal(int c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }

        static string ReadKey(Cur c)
        {
            if (c.P == '"') return ReadQuoted(c);
            int st = c.I;
            while (!c.Eol && !Chars.KeyBad(c.S[c.I])) c.I++;
            if (c.I == st) throw c.Fail("이름이 와야 한다 (특수문자가 든 이름은 따옴표로)");
            return c.S.Substring(st, c.I - st);
        }

        static List<string> ReadPath(Cur c)
        {
            if (c.P == '.')
            {
                int n = c.At(1);
                if (n == -1 || Chars.IsSp(n) || n == ':')
                {
                    c.I++;
                    return new List<string>();
                }
            }
            var segs = new List<string> { ReadKey(c) };
            while (c.P == '.')
            {
                c.I++;
                segs.Add(ReadKey(c));
            }
            return segs;
        }

        // ───────── 타입 ─────────

        static string ReadWord(Cur c)
        {
            int st = c.I;
            while (!c.Eol && !Chars.TypeWordBad(c.S[c.I])) c.I++;
            if (c.I == st) throw c.Fail("타입이 와야 한다");
            return c.S.Substring(st, c.I - st);
        }

        static GType ReadType(Cur c)
        {
            c.Skip();
            int ch = c.P;
            if (ch == '[')
            {
                c.I++;
                GType of = ReadType(c);
                c.Skip();
                c.Expect(']');
                return new GType { K = Kind.List, Of = of };
            }
            if (ch == '{')
            {
                c.I++;
                var fields = new List<Field>();
                for (;;)
                {
                    c.Skip();
                    if (c.P == '}')
                    {
                        c.I++;
                        break;
                    }
                    if (c.Eol) throw c.Fail("`}` 가 와야 한다");
                    int at = c.I;
                    string name = ReadKey(c);
                    foreach (Field f in fields)
                        if (f.Name == name) throw c.FailAt("레코드 타입에 같은 이름 " + name, at);
                    c.Skip();
                    c.Expect(':');
                    GType type = ReadType(c);
                    bool optional = false;
                    if (c.P == '?')
                    {
                        c.I++;
                        optional = true;
                    }
                    fields.Add(new Field { Name = name, Type = type, Optional = optional });
                }
                return new GType { K = Kind.Rec, Fields = fields };
            }
            string word = ReadWord(c);
            switch (word)
            {
                case "enum":
                case "ref":
                    c.Skip();
                    c.Expect('(');
                    c.Skip();
                    ReadWord(c);
                    c.Skip();
                    c.Expect(')');
                    return GType.Str; // enum(..)·ref(..) 는 글과 같게 읽는다
                case "int": return GType.Int;
                case "num": return GType.Num;
                case "str": return GType.Str;
                case "bool": return GType.Bool;
                case "any": return GType.Any;
                default: return new GType { K = Kind.Named, Name = word };
            }
        }

        static GType ReadColType(Cur c, out bool optional)
        {
            GType t = ReadType(c);
            optional = false;
            if (c.P == '?')
            {
                c.I++;
                optional = true;
            }
            return t;
        }

        static GType ReadTypeDef(Cur c)
        {
            GType first = ReadType(c);
            c.Skip();
            if (c.P != '|') return first;
            var alts = new List<GType> { first };
            while (c.P == '|')
            {
                c.I++;
                alts.Add(ReadType(c));
                c.Skip();
            }
            var variants = new List<List<Field>>();
            foreach (GType a in alts)
            {
                if (a.K != Kind.Rec || a.Fields.Count == 0) throw c.Fail("합 타입의 변형은 비지 않은 레코드 {…} 여야 한다");
                if (a.Fields[0].Optional) throw c.Fail("합 타입 변형의 첫 키는 ? 를 못 붙인다");
                foreach (List<Field> v in variants)
                    if (v[0].Name == a.Fields[0].Name) throw c.Fail("합 타입 변형의 첫 키 " + a.Fields[0].Name + " 가 겹친다");
                variants.Add(a.Fields);
            }
            return new GType { K = Kind.Sum, Variants = variants };
        }

        readonly Dictionary<string, GType> types = new Dictionary<string, GType>();

        GType Resolve(Cur c, GType t)
        {
            int n = 0;
            while (t.K == Kind.Named)
            {
                GType r;
                if (!types.TryGetValue(t.Name, out r)) throw c.Fail("모르는 타입 " + t.Name + " (@type 을 먼저 정의해야 한다)");
                t = r;
                if (++n > 64) throw c.Fail("타입이 서로를 끝없이 가리킨다");
            }
            return t;
        }

        // ───────── 값 ─────────

        static bool AtEnd(Cur c, Ctx x)
        {
            if (c.Eol) return true;
            char ch = c.S[c.I];
            if (x.Ws && Chars.IsSp(ch)) return true;
            return x.Nested ? ch == ';' || ch == ']' || ch == '}' : ch == '|';
        }

        static string ReadBare(Cur c, Ctx x)
        {
            int st = c.I;
            while (!AtEnd(c, x)) c.I++;
            int e = c.I;
            while (e > st && Chars.IsSp(c.S[e - 1])) e--;
            return c.S.Substring(st, e - st);
        }

        /// <summary><c>-?(0|[1-9]\d*)</c> 의 끝 위치, 없으면 -1.</summary>
        static int ScanInt(Cur c)
        {
            int j = c.I;
            if (c.CharAt(j) == '-') j++;
            int d = c.CharAt(j);
            if (d == '0') return j + 1;
            if (!Chars.IsDigit(d)) return -1;
            return Digits(c, j);
        }

        static int Digits(Cur c, int j)
        {
            while (Chars.IsDigit(c.CharAt(j))) j++;
            return j;
        }

        /// <summary>정수 글 (부호와 숫자뿐) 을 안전 범위 안에서만 읽는다.</summary>
        static bool TrySafeInt(string txt, out long v)
        {
            bool neg = txt.Length > 0 && txt[0] == '-';
            string d = neg ? txt.Substring(1) : txt;
            v = 0;
            if (d.Length == 0 || d.Length > 16) return false;
            long n = long.Parse(d, NumberStyles.None, CultureInfo.InvariantCulture);
            if (n > Chars.Safe) return false;
            v = neg ? -n : n;
            return true;
        }

        static object ReadInt(Cur c)
        {
            int end = ScanInt(c);
            if (end < 0) throw c.Fail("정수가 와야 한다");
            int nx = c.CharAt(end);
            if (nx == '.' || nx == 'e' || nx == 'E') throw c.Fail("정수 칸에 소수점·지수는 못 쓴다 (num 열이어야 한다)");
            long v;
            if (!TrySafeInt(c.S.Substring(c.I, end - c.I), out v)) throw c.Fail("정수가 안전 범위(±2^53-1)를 벗어난다");
            c.I = end;
            return v;
        }

        static object ReadNum(Cur c)
        {
            int end = ScanInt(c);
            if (end < 0) throw c.Fail("수가 와야 한다");
            bool fracExp = false;
            if (c.CharAt(end) == '.' && Chars.IsDigit(c.CharAt(end + 1)))
            {
                end = Digits(c, end + 1);
                fracExp = true;
            }
            int ex = c.CharAt(end);
            if (ex == 'e' || ex == 'E')
            {
                int j = end + 1;
                int sg = c.CharAt(j);
                if (sg == '+' || sg == '-') j++;
                if (Chars.IsDigit(c.CharAt(j)))
                {
                    end = Digits(c, j);
                    fracExp = true;
                }
            }
            string txt = c.S.Substring(c.I, end - c.I);
            object result;
            if (!fracExp)
            {
                long v;
                if (!TrySafeInt(txt, out v)) throw c.Fail("정수가 안전 범위(±2^53-1)를 벗어난다");
                result = v;
            }
            else
            {
                double f;
                try
                {
                    f = double.Parse(txt, NumberStyles.Float, CultureInfo.InvariantCulture);
                }
                catch (OverflowException)
                {
                    // 옛 .NET Framework·Mono 는 넘치면 던진다 (.NET Core 3.0+ 는 무한대)
                    f = double.PositiveInfinity;
                }
                if (double.IsInfinity(f) || double.IsNaN(f)) throw c.Fail("수가 너무 크다");
                result = NumberValue(f);
            }
            c.I = end;
            return result;
        }

        /// <summary>JS 의 수처럼: 안전 범위의 정수값은 long, 아니면 double.</summary>
        internal static object NumberValue(double f)
        {
            if (Math.Floor(f) == f && Math.Abs(f) <= Chars.Safe) return (long)f;
            return f;
        }

        static bool WordEnd(Cur c, string w)
        {
            if (!c.StartsWith(w)) return false;
            int n = c.At(w.Length);
            return n == -1 || Chars.IsJsWs(n) || n == ';' || n == ']' || n == '}' || n == '|';
        }

        static object ParseAny(Cur c)
        {
            c.Skip();
            int ch = c.P;
            if (ch == '~')
            {
                c.I++;
                return null;
            }
            if (ch == '"') return ReadQuoted(c);
            if (ch == '[')
            {
                c.I++;
                var arr = new List<object>();
                c.Skip();
                if (c.P == ']')
                {
                    c.I++;
                    return arr;
                }
                for (;;)
                {
                    arr.Add(ParseAny(c));
                    c.Skip();
                    if (c.P == ';')
                    {
                        c.I++;
                        c.Skip();
                        if (c.P == ']')
                        {
                            c.I++;
                            return arr;
                        }
                        continue;
                    }
                    if (c.P == ']')
                    {
                        c.I++;
                        return arr;
                    }
                    throw c.Fail("`;` 또는 `]` 가 와야 한다");
                }
            }
            if (ch == '{')
            {
                c.I++;
                var o = new Dictionary<string, object>();
                c.Skip();
                if (c.P == '}')
                {
                    c.I++;
                    return o;
                }
                for (;;)
                {
                    c.Skip();
                    int at = c.I;
                    string k = ReadKey(c);
                    if (o.ContainsKey(k)) throw c.FailAt("키 " + k + " 가 겹친다", at);
                    c.Skip();
                    c.Expect('=');
                    o[k] = ParseAny(c);
                    c.Skip();
                    if (c.P == ';')
                    {
                        c.I++;
                        c.Skip();
                        if (c.P == '}')
                        {
                            c.I++;
                            return o;
                        }
                        continue;
                    }
                    if (c.P == '}')
                    {
                        c.I++;
                        return o;
                    }
                    throw c.Fail("`;` 또는 `}` 가 와야 한다");
                }
            }
            if (ch == '-' || Chars.IsDigit(ch)) return ReadNum(c);
            if (WordEnd(c, "true"))
            {
                c.I += 4;
                return true;
            }
            if (WordEnd(c, "false"))
            {
                c.I += 5;
                return false;
            }
            throw c.Fail("any 칸에는 ~ true false 수 \"글\" [목록] {객체} 만 온다 (글은 따옴표)");
        }

        static Field FindField(List<Field> fields, string name)
        {
            foreach (Field f in fields)
                if (f.Name == name) return f;
            return null;
        }

        static List<Field> FindVariant(List<List<Field>> variants, string firstKey)
        {
            foreach (List<Field> v in variants)
                if (v[0].Name == firstKey) return v;
            return null;
        }

        Dictionary<string, object> ParseRecFull(Cur c, GType t)
        {
            int open = c.I;
            c.Expect('{');
            List<Field> fields = t.K == Kind.Rec ? t.Fields : null;
            var o = new Dictionary<string, object>();
            c.Skip();
            if (c.P == '}') c.I++;
            else
            {
                for (;;)
                {
                    c.Skip();
                    int at = c.I;
                    string key = ReadKey(c);
                    if (fields == null)
                    {
                        fields = FindVariant(t.Variants, key);
                        if (fields == null) throw c.FailAt("합 타입 변형 중에 첫 키가 " + key + " 인 것이 없다", at);
                    }
                    Field f = FindField(fields, key);
                    if (f == null) throw c.FailAt("모르는 키 " + key, at);
                    if (o.ContainsKey(key)) throw c.FailAt("키 " + key + " 가 겹친다", at);
                    c.Skip();
                    c.Expect('=');
                    c.Skip();
                    if (c.Eol || c.P == ';' || c.P == '}') throw c.Fail("값이 없다");
                    o[key] = ParseVal(c, f.Type, Ctx.NestedCtx);
                    c.Skip();
                    if (c.P == ';')
                    {
                        c.I++;
                        c.Skip();
                        if (c.P == '}')
                        {
                            c.I++;
                            break;
                        }
                        continue;
                    }
                    if (c.P == '}')
                    {
                        c.I++;
                        break;
                    }
                    throw c.Fail("`;` 또는 `}` 가 와야 한다");
                }
            }
            if (fields == null) throw c.FailAt("합 타입 레코드가 비었다", open);
            foreach (Field f in fields)
                if (!f.Optional && !o.ContainsKey(f.Name)) throw c.FailAt("필수 키 " + f.Name + " 가 없다", open);
            return o;
        }

        /// <summary>합 타입의 짧은 쓰기: <c>gold 650</c>, <c>item wooden_sword 1</c> — 첫 키 이름 뒤에 값이 필드 차례로.</summary>
        Dictionary<string, object> ParseShort(Cur c, GType t, Ctx x)
        {
            int at = c.I;
            string key = ReadKey(c);
            List<Field> v = FindVariant(t.Variants, key);
            if (v == null) throw c.FailAt("합 타입 변형 중에 첫 키가 " + key + " 인 것이 없다", at);
            var o = new Dictionary<string, object>();
            for (int i = 0; i < v.Count; i++)
            {
                Field f = v[i];
                c.Skip();
                if (AtEnd(c, new Ctx(x.Nested, false)))
                {
                    if (i == 0) throw c.Fail("값이 없다");
                    for (int r = i; r < v.Count; r++)
                        if (!v[r].Optional) throw c.FailAt("필수 값 " + v[r].Name + " 가 모자란다", at);
                    break;
                }
                o[f.Name] = ParseVal(c, f.Type, new Ctx(x.Nested, true));
            }
            return o;
        }

        static bool IsNullAt(Cur c)
        {
            if (c.P != '~') return false;
            int n = c.At(1);
            return n == -1 || Chars.IsSp(n) || n == '|' || n == ';' || n == ']' || n == '}';
        }

        object ParseVal(Cur c, GType t0, Ctx x)
        {
            GType t = Resolve(c, t0);
            c.Skip();
            if (IsNullAt(c))
            {
                c.I++;
                return null;
            }
            switch (t.K)
            {
                case Kind.Int:
                    return ReadInt(c);
                case Kind.Num:
                    return ReadNum(c);
                case Kind.Bool:
                {
                    int st = c.I;
                    while (!c.Eol && c.S[c.I] >= 'a' && c.S[c.I] <= 'z') c.I++;
                    string w = c.S.Substring(st, c.I - st);
                    if (w == "true") return true;
                    if (w == "false") return false;
                    throw c.FailAt("true 또는 false 가 와야 한다", st);
                }
                case Kind.Str:
                {
                    if (c.P == '"') return ReadQuoted(c);
                    int st = c.I;
                    string s = ReadBare(c, x);
                    if (s.Length == 0) throw c.FailAt("빈 글은 \"\" 로 쓴다", st);
                    return s;
                }
                case Kind.Any:
                    return ParseAny(c);
                case Kind.List:
                {
                    c.Expect('[');
                    var arr = new List<object>();
                    c.Skip();
                    if (c.P == ']')
                    {
                        c.I++;
                        return arr;
                    }
                    for (;;)
                    {
                        c.Skip();
                        if (c.Eol || c.P == ';' || c.P == ']') throw c.Fail("빈 항목 (빈 글은 \"\")");
                        arr.Add(ParseVal(c, t.Of, Ctx.NestedCtx));
                        c.Skip();
                        if (c.P == ';')
                        {
                            c.I++;
                            c.Skip();
                            if (c.P == ']')
                            {
                                c.I++;
                                return arr;
                            }
                            continue;
                        }
                        if (c.P == ']')
                        {
                            c.I++;
                            return arr;
                        }
                        throw c.Fail("`;` 또는 `]` 가 와야 한다");
                    }
                }
                case Kind.Rec:
                    if (c.P != '{') throw c.Fail("레코드는 { } 로 쓴다");
                    return ParseRecFull(c, t);
                case Kind.Sum:
                    return c.P == '{' ? ParseRecFull(c, t) : ParseShort(c, t, x);
                default:
                    throw c.Fail("내부 오류: 타입");
            }
        }

        // ───────── 지시문 (@enum @ref @doc) ─────────
        // 값 트리에는 영향이 없는 읽기 전용 꼬리표 — Rust·Lua 읽기처럼 문법과 겹침만 확인하고 버린다.

        readonly HashSet<string> enums = new HashSet<string>();
        readonly HashSet<string> refs = new HashSet<string>();
        readonly HashSet<string> docs = new HashSet<string>();

        /// <summary><c>파일#시트경로.키열</c> 의 <c>#</c> 뒤 — <c>.키열</c> 은 뿌리 배열.</summary>
        static void ReadTarget(Cur c, out List<string> sheet, out string key)
        {
            if (c.P == '.')
            {
                c.I++;
                sheet = new List<string>();
                key = ReadKey(c);
                return;
            }
            List<string> p = ReadPath(c);
            if (p.Count == 0) throw c.Fail("시트 경로와 열 이름이 와야 한다");
            key = p[p.Count - 1];
            p.RemoveAt(p.Count - 1);
            sheet = p;
        }

        void Directive(string dir, Cur c)
        {
            c.Skip();
            int at = c.I;
            if (dir == "enum")
            {
                string name = ReadWord(c);
                if (enums.Contains(name)) throw c.FailAt("@enum " + name + " 이 이미 있다", at);
                c.Skip();
                c.Expect('=');
                var values = new List<string>();
                for (;;)
                {
                    c.Skip();
                    string v;
                    if (c.P == '"') v = ReadQuoted(c);
                    else
                    {
                        int vs = c.I;
                        while (!c.Eol && c.P != '|') c.I++;
                        v = Chars.TrimJs(c.S.Substring(vs, c.I - vs));
                    }
                    if (v.Length == 0) throw c.Fail("고를 값이 비었다");
                    if (values.Contains(v)) throw c.Fail("값 " + v + " 가 겹친다");
                    values.Add(v);
                    c.Skip();
                    if (c.Eol) break;
                    if (c.P != '|') throw c.Fail("`|` 가 와야 한다");
                    c.I++;
                }
                enums.Add(name);
            }
            else if (dir == "ref")
            {
                string kind = ReadWord(c);
                if (refs.Contains(kind)) throw c.FailAt("@ref " + kind + " 가 이미 있다", at);
                c.Skip();
                c.Expect('=');
                c.Skip();
                while (!c.Eol && !Chars.IsSp(c.P) && c.P != '#') c.I++;
                if (c.P != '#') throw c.Fail("`파일#시트경로.키열` 모양이어야 한다 (같은 파일이면 `#` 앞을 비운다)");
                c.I++;
                List<string> sheet;
                string key;
                ReadTarget(c, out sheet, out key);
                for (;;)
                {
                    c.Skip();
                    if (c.Eol) break;
                    int oat = c.I;
                    string w = ReadWord(c);
                    if ((w == "label" || w == "icon") && c.P == '=')
                    {
                        c.I++;
                        ReadKey(c);
                    }
                    else throw c.FailAt("모르는 @ref 옵션 " + w, oat);
                }
                refs.Add(kind);
            }
            else
            {
                List<string> sheet;
                string col;
                ReadTarget(c, out sheet, out col);
                string id = string.Join("\u0000", sheet) + "\u0001" + col;
                if (docs.Contains(id)) throw c.FailAt("이 열의 @doc 이 이미 있다", at);
                c.Skip();
                c.Expect('=');
                c.Skip();
                string txt;
                if (c.P == '"')
                {
                    txt = ReadQuoted(c);
                    c.Skip();
                    if (!c.Eol) throw c.Fail("설명 뒤에 글자가 남았다");
                }
                else txt = Chars.TrimJs(c.S.Substring(c.I));
                if (txt.Length == 0) throw c.Fail("설명이 비었다");
                docs.Add(id);
            }
        }

        // ───────── 읽기 ─────────

        sealed class RowInfo
        {
            public Dictionary<string, object> Obj;
            public string Key;
        }

        sealed class SheetInfo
        {
            public List<string> Path;
            public List<RowInfo> Rows;
            public Dictionary<string, RowInfo> ByKey;
        }

        object root;
        bool hasRoot;
        readonly List<SheetInfo> sheets = new List<SheetInfo>();

        void Place(List<string> path, object val, Cur c, int at)
        {
            if (path.Count == 0)
            {
                if (hasRoot) throw c.FailAt("뿌리가 이미 정해졌다", at);
                root = val;
                hasRoot = true;
                return;
            }
            if (!hasRoot)
            {
                root = new Dictionary<string, object>();
                hasRoot = true;
            }
            object cur = root;
            for (int i = 0; i < path.Count - 1; i++)
            {
                var d = cur as Dictionary<string, object>;
                if (d == null) throw c.FailAt("경로 중간이 객체가 아니다", at);
                object nx;
                if (!d.TryGetValue(path[i], out nx))
                {
                    nx = new Dictionary<string, object>();
                    d[path[i]] = nx;
                }
                cur = nx;
            }
            var last = cur as Dictionary<string, object>;
            if (last == null) throw c.FailAt("경로 중간이 객체가 아니다", at);
            string k = path[path.Count - 1];
            if (last.ContainsKey(k)) throw c.FailAt("키 " + Chars.PathText(path) + " 가 이미 있다", at);
            last[k] = val;
        }

        /// <summary>하위 시트면 부모 시트: 경로에서 마지막 조각을 뺀 경로의 앞선 시트 (없으면 null).</summary>
        SheetInfo ParentOf(List<string> spath)
        {
            if (spath.Count == 0) return null;
            List<string> pp = spath.GetRange(0, spath.Count - 1);
            for (int j = sheets.Count - 1; j >= 0; j--)
                if (Chars.PathEq(sheets[j].Path, pp)) return sheets[j];
            return null;
        }

        public object Run(string text)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            if (text.Length > 0 && text[0] == (char)0xFEFF) text = text.Substring(1);
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string l = lines[i];
                if (l.Length > 0 && l[l.Length - 1] == '\r') lines[i] = l.Substring(0, l.Length - 1);
            }

            int li = 0;
            while (li < lines.Length)
            {
                string line = lines[li];
                int ln = li + 1;
                li++;
                if (Chars.IsBlank(line) || Chars.IsComment(line)) continue;
                var c = new Cur(line, ln);
                c.Skip();
                if (c.P != '@') throw c.Fail("블록 밖의 줄 (@type @props @sheet 로 시작해야 한다)");
                c.I++;
                int st = c.I;
                while (!c.Eol && !Chars.IsSp(c.P)) c.I++;
                string dir = c.S.Substring(st, c.I - st);
                switch (dir)
                {
                    case "type":
                    {
                        c.Skip();
                        int at = c.I;
                        string name = ReadWord(c);
                        if (types.ContainsKey(name)) throw c.FailAt("타입 " + name + " 이 이미 있다", at);
                        c.Skip();
                        c.Expect('=');
                        GType def = ReadTypeDef(c);
                        c.Skip();
                        if (!c.Eol) throw c.Fail("타입 정의 뒤에 글자가 남았다");
                        types[name] = def;
                        break;
                    }
                    case "props":
                        li = Props(c, lines, li);
                        break;
                    case "sheet":
                        li = Sheet(c, lines, li);
                        break;
                    case "enum":
                    case "ref":
                    case "doc":
                        Directive(dir, c);
                        break;
                    default:
                        throw c.Fail("모르는 블록 @" + dir);
                }
            }
            return hasRoot ? root : new Dictionary<string, object>();
        }

        int Props(Cur c, string[] lines, int li)
        {
            c.Skip();
            List<string> bpath = c.Eol ? new List<string>() : ReadPath(c);
            c.Skip();
            if (!c.Eol) throw c.Fail("@props 줄 뒤에 글자가 남았다");
            while (li < lines.Length && !Chars.IsBlank(lines[li]) && !Chars.StartsBlock(lines[li]))
            {
                string l = lines[li];
                int n2 = li + 1;
                li++;
                if (Chars.IsComment(l)) continue;
                var e = new Cur(l, n2);
                e.Skip();
                int at = e.I;
                List<string> epath = ReadPath(e);
                e.Skip();
                e.Expect(':');
                GType type = ReadType(e);
                e.Skip();
                if (e.P == '?') throw e.Fail("props 항목은 ? 를 못 붙인다");
                e.Expect('=');
                e.Skip();
                if (e.Eol) throw e.Fail("값이 없다 (빈 글은 \"\")");
                object val = ParseVal(e, type, Ctx.Top);
                e.Skip();
                if (!e.Eol) throw e.Fail("값 뒤에 글자가 남았다");
                var full = new List<string>(bpath);
                full.AddRange(epath);
                Place(full, val, e, at);
            }
            return li;
        }

        enum CellKind { Parent, MapKey, Col }

        int Sheet(Cur c, string[] lines, int li)
        {
            c.Skip();
            List<string> spath = ReadPath(c);
            string key = null;
            bool map = false, opt = false;
            for (;;)
            {
                c.Skip();
                if (c.Eol) break;
                int at = c.I;
                string w = ReadWord(c);
                if (w == "map") map = true;
                else if (w == "opt") opt = true;
                else if (w == "key" && c.P == '=')
                {
                    c.I++;
                    key = ReadKey(c);
                }
                else throw c.FailAt("모르는 @sheet 옵션 " + w, at);
            }
            // 머리줄
            while (li < lines.Length && Chars.IsComment(lines[li])) li++;
            if (li >= lines.Length || Chars.IsBlank(lines[li]) || Chars.StartsBlock(lines[li]))
                throw c.FailAt("@sheet 다음 줄에 머리줄이 와야 한다", c.S.Length);
            string hl = lines[li];
            int hln = li + 1;
            li++;
            var h = new Cur(hl, hln);
            h.Skip();
            SheetInfo parent = ParentOf(spath);
            bool isChild = false;
            bool first = true;
            var cols = new List<Column>();
            for (;;)
            {
                h.Skip();
                if (h.Eol && !first) break;
                int at = h.I;
                if (first && h.P == '^')
                {
                    h.I++;
                    isChild = true;
                }
                else
                {
                    List<string> cpath = ReadPath(h);
                    if (cpath.Count == 0) throw h.FailAt("열 이름이 와야 한다", at);
                    h.Skip();
                    h.Expect(':');
                    bool optional;
                    GType type = ReadColType(h, out optional);
                    if (first && map)
                    {
                        if (type.K != Kind.Str || optional || cpath.Count != 1) throw h.FailAt("map 시트의 첫 열은 `이름:str` 이어야 한다", at);
                    }
                    else
                    {
                        foreach (Column o in cols)
                            if (Chars.PathEq(o.Path, cpath)) throw h.FailAt("열 " + Chars.PathText(cpath) + " 가 겹친다", at);
                        cols.Add(new Column { Path = cpath, Type = type, Optional = optional });
                    }
                }
                first = false;
                h.Skip();
                if (h.Eol) break;
                if (h.P != '|') throw h.Fail("`|` 가 와야 한다");
                h.I++;
            }
            if (parent != null && !isChild) throw h.FailAt("하위 시트의 첫 열은 ^ 이어야 한다", 0);
            if (parent == null && isChild) throw h.FailAt("^ 열은 부모 시트가 있는 하위 시트에만 쓴다", 0);
            if (isChild && map) throw h.FailAt("하위 시트는 map 이 아니다", 0);
            if (opt && !isChild) throw h.FailAt("opt 는 하위 시트에만 쓴다", 0);
            if (map && key != null) throw h.FailAt("map 시트의 키는 첫 열이다 (key= 를 못 쓴다)", 0);
            if (key != null)
            {
                bool found = false;
                foreach (Column o in cols)
                    if (o.Path.Count == 1 && o.Path[0] == key) found = true;
                if (!found) throw h.FailAt("key=" + key + " 열이 없다", 0);
            }
            string field = spath.Count > 0 ? spath[spath.Count - 1] : "";
            // 붙일 자리 마련
            Dictionary<string, object> mapContainer = null;
            List<object> listContainer = null;
            if (parent == null)
            {
                object container;
                if (map) container = mapContainer = new Dictionary<string, object>();
                else container = listContainer = new List<object>();
                Place(spath, container, c, 0);
            }
            else if (!opt)
            {
                foreach (RowInfo pr in parent.Rows) pr.Obj[field] = new List<object>();
            }

            var cells = new List<CellKind>();
            var cellCols = new List<Column>();
            if (isChild)
            {
                cells.Add(CellKind.Parent);
                cellCols.Add(null);
            }
            if (map)
            {
                cells.Add(CellKind.MapKey);
                cellCols.Add(null);
            }
            foreach (Column col in cols)
            {
                cells.Add(CellKind.Col);
                cellCols.Add(col);
            }

            var info = new SheetInfo { Path = spath, Rows = new List<RowInfo>(), ByKey = new Dictionary<string, RowInfo>() };
            while (li < lines.Length && !Chars.IsBlank(lines[li]) && !Chars.StartsBlock(lines[li]))
            {
                string l = lines[li];
                int n2 = li + 1;
                li++;
                if (Chars.IsComment(l)) continue;
                var r = new Cur(l, n2);
                r.Skip();
                var obj = new Dictionary<string, object>();
                string parentKey = null, mapKey = null;
                bool ended = false;
                for (int ci = 0; ci < cells.Count; ci++)
                {
                    if (ci > 0 && !ended)
                    {
                        r.Skip();
                        if (r.Eol) ended = true;
                        else
                        {
                            if (r.P != '|') throw r.Fail("`|` 가 와야 한다");
                            r.I++;
                        }
                    }
                    object val = null;
                    bool has = false;
                    if (!ended)
                    {
                        r.Skip();
                        if (!(r.Eol || r.P == '|'))
                        {
                            val = ParseVal(r, cells[ci] == CellKind.Col ? cellCols[ci].Type : GType.Str, Ctx.Top);
                            has = true;
                        }
                    }
                    if (cells[ci] == CellKind.Parent)
                    {
                        parentKey = val as string;
                        if (parentKey == null) throw r.Fail("^ 칸(부모 줄 키)이 비었다");
                    }
                    else if (cells[ci] == CellKind.MapKey)
                    {
                        mapKey = val as string;
                        if (mapKey == null) throw r.Fail("키 칸이 비었다");
                    }
                    else
                    {
                        Column col = cellCols[ci];
                        // 점 경로의 가운데 객체는 칸이 비어도 만든다
                        Dictionary<string, object> cur = obj;
                        for (int s = 0; s < col.Path.Count - 1; s++)
                        {
                            object nx;
                            if (!cur.TryGetValue(col.Path[s], out nx))
                            {
                                nx = new Dictionary<string, object>();
                                cur[col.Path[s]] = nx;
                            }
                            cur = nx as Dictionary<string, object>;
                            if (cur == null) throw r.Fail("열 경로 중간이 객체가 아니다");
                        }
                        if (!has)
                        {
                            if (!col.Optional)
                                throw r.FailAt("열 " + Chars.PathText(col.Path) + " 이 비었다 (필수 열; 빼려면 타입에 ? 를 붙인다)", ended ? l.Length : r.I);
                        }
                        else cur[col.Path[col.Path.Count - 1]] = val;
                    }
                }
                r.Skip();
                if (!r.Eol) throw r.Fail("열이 머리줄보다 많다");

                // 붙이고 키 계산
                string fullKey;
                if (parent == null)
                {
                    if (map)
                    {
                        if (mapContainer.ContainsKey(mapKey)) throw r.FailAt("map 키 " + mapKey + " 가 겹친다", 0);
                        mapContainer[mapKey] = obj;
                        fullKey = mapKey;
                    }
                    else
                    {
                        listContainer.Add(obj);
                        fullKey = OwnKey(r, key, obj, info.Rows.Count);
                    }
                }
                else
                {
                    RowInfo pr;
                    if (!parent.ByKey.TryGetValue(parentKey, out pr)) throw r.FailAt("부모 줄 " + parentKey + " 가 없다", 0);
                    object slot;
                    if (!pr.Obj.TryGetValue(field, out slot))
                    {
                        slot = new List<object>();
                        pr.Obj[field] = slot;
                    }
                    var arr = slot as List<object>;
                    if (arr == null) throw r.FailAt("부모 줄의 " + field + " 가 배열이 아니다", 0);
                    fullKey = pr.Key + "/" + OwnKey(r, key, obj, arr.Count);
                    arr.Add(obj);
                }
                if (info.ByKey.ContainsKey(fullKey)) throw r.FailAt("키 " + fullKey + " 가 겹친다", 0);
                var row = new RowInfo { Obj = obj, Key = fullKey };
                info.ByKey[fullKey] = row;
                info.Rows.Add(row);
            }
            sheets.Add(info);
            return li;
        }

        /// <summary>줄의 자기 키: <c>key=</c> 열의 값 글 (JS 의 String(v)), 없으면 배열 안 번호.</summary>
        static string OwnKey(Cur r, string key, Dictionary<string, object> obj, int idx)
        {
            if (key == null) return idx.ToString(CultureInfo.InvariantCulture);
            object kv;
            if (!obj.TryGetValue(key, out kv) || kv == null) throw r.FailAt("키 열 " + key + " 가 비었다", 0);
            return JsonText.JsString(kv);
        }
    }
}

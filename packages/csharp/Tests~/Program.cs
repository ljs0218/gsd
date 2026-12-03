// GSD 읽기 (packages/csharp/Runtime) 검사 — 명세 SPEC.md, 공용 표본 fixtures/:
//   - `<이름>.gsd` 를 읽은 값이 같은 이름 `.json` 과 같다 (정수는 long, 아니면 double 로 종류까지 비교;
//     객체 키 차례도 본다)
//   - `<이름>.bad.gsd` 는 GsdException 이 나고, 그 Line 이 `.bad.line` 과 같다
//   - examples/*.gsd 는 오류 없이 읽힌다
//
//     dotnet run --project "packages/csharp/Tests~"

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using GsdFormat;

static class Program
{
    static int failures, count;

    static void Check(string what, bool ok, string detail = null)
    {
        count++;
        if (ok) return;
        failures++;
        Console.WriteLine("  X  " + what + (detail != null ? "  (" + detail + ")" : ""));
    }

    static string FindRoot()
    {
        string env = Environment.GetEnvironmentVariable("GSD_ROOT");
        if (!string.IsNullOrEmpty(env)) return env;
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var d = new DirectoryInfo(start);
            while (d != null)
            {
                if (Directory.Exists(Path.Combine(d.FullName, "fixtures")) && File.Exists(Path.Combine(d.FullName, "SPEC.md")))
                    return d.FullName;
                d = d.Parent;
            }
        }
        throw new Exception("저장소 뿌리(fixtures/ 와 SPEC.md)를 찾지 못했다 — GSD_ROOT 로 알려 준다");
    }

    // ───────── JSON → 같은 모양의 트리 (정수 글은 long, 소수·지수 글은 double) ─────────

    static object FromJson(JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
            {
                var o = new Dictionary<string, object>();
                foreach (JsonProperty p in e.EnumerateObject()) o[p.Name] = FromJson(p.Value);
                return o;
            }
            case JsonValueKind.Array:
                return e.EnumerateArray().Select(FromJson).ToList();
            case JsonValueKind.String:
                return e.GetString();
            case JsonValueKind.Number:
            {
                string raw = e.GetRawText();
                if (raw.IndexOfAny(new[] { '.', 'e', 'E' }) < 0) return long.Parse(raw);
                return e.GetDouble();
            }
            case JsonValueKind.True:
                return true;
            case JsonValueKind.False:
                return false;
            default:
                return null;
        }
    }

    static object ParseJson(string text)
    {
        using (JsonDocument doc = JsonDocument.Parse(text))
            return FromJson(doc.RootElement);
    }

    /// <summary>같은 트리인가. 다르면 위치 글. ordered 면 객체 키 차례도 본다.</summary>
    static string Diff(object a, object b, string path, bool ordered)
    {
        if (a == null || b == null)
            return a == null && b == null ? null : path + ": " + Show(a) + " ~= " + Show(b);
        if (a.GetType() != b.GetType())
            return path + ": 종류 " + a.GetType().Name + " ~= " + b.GetType().Name + " (" + Show(a) + " / " + Show(b) + ")";
        if (a is Dictionary<string, object> da)
        {
            var db = (Dictionary<string, object>)b;
            if (da.Count != db.Count) return path + ": 키 수 " + da.Count + " ~= " + db.Count;
            if (ordered && !da.Keys.SequenceEqual(db.Keys))
                return path + ": 키 차례 [" + string.Join(",", da.Keys) + "] ~= [" + string.Join(",", db.Keys) + "]";
            foreach (var kv in da)
            {
                if (!db.TryGetValue(kv.Key, out object w)) return path + "." + kv.Key + ": 한쪽에 없다";
                string d = Diff(kv.Value, w, path + "." + kv.Key, ordered);
                if (d != null) return d;
            }
            return null;
        }
        if (a is List<object> la)
        {
            var lb = (List<object>)b;
            if (la.Count != lb.Count) return path + ": 길이 " + la.Count + " ~= " + lb.Count;
            for (int i = 0; i < la.Count; i++)
            {
                string d = Diff(la[i], lb[i], path + "[" + i + "]", ordered);
                if (d != null) return d;
            }
            return null;
        }
        return a.Equals(b) ? null : path + ": " + Show(a) + " ~= " + Show(b);
    }

    static string Show(object v)
    {
        return v == null ? "null" : Gsd.ToJson(v);
    }

    static string[] Sorted(string dir, string pattern)
    {
        string[] fs = Directory.GetFiles(dir, pattern);
        Array.Sort(fs, StringComparer.Ordinal);
        return fs;
    }

    static int Main()
    {
        string root = FindRoot();
        string fx = Path.Combine(root, "fixtures");
        int good = 0, bad = 0, examples = 0;

        // 공용 표본
        foreach (string f in Sorted(fx, "*.gsd"))
        {
            string name = Path.GetFileName(f);
            if (name.EndsWith(".bad.gsd", StringComparison.Ordinal))
            {
                string stem = name.Substring(0, name.Length - ".gsd".Length);
                int want = int.Parse(File.ReadAllText(Path.Combine(fx, stem + ".line")).Trim());
                GsdException err = null;
                try
                {
                    Gsd.Parse(File.ReadAllText(f));
                }
                catch (GsdException e)
                {
                    err = e;
                }
                Check("bad " + stem + " 은 오류", err != null, "읽혔다");
                if (err != null) Check("bad " + stem + " 오류 줄", err.Line == want, err.Message + " / 기대 줄 " + want);
                bad++;
                continue;
            }
            string stemGood = name.Substring(0, name.Length - ".gsd".Length);
            object got;
            try
            {
                got = Gsd.Parse(File.ReadAllText(f));
            }
            catch (GsdException e)
            {
                Check("표본 " + stemGood, false, e.Message);
                continue;
            }
            object want2 = ParseJson(File.ReadAllText(Path.Combine(fx, stemGood + ".json")));
            Check("표본 " + stemGood, Diff(got, want2, "$", false) == null, Diff(got, want2, "$", false));
            Check("표본 " + stemGood + " 키 차례", Diff(got, want2, "$", true) == null, Diff(got, want2, "$", true));
            // ToJson 을 다시 JSON 으로 읽으면 같은 트리 (차례까지)
            object back = ParseJson(Gsd.ToJson(got));
            Check("표본 " + stemGood + " ToJson 왕복", Diff(got, back, "$", true) == null, Diff(got, back, "$", true));
            object backIndented = ParseJson(Gsd.ToJson(got, true));
            Check("표본 " + stemGood + " ToJson(indent) 왕복", Diff(got, backIndented, "$", true) == null);
            good++;
        }
        Check("표본이 충분하다", good >= 10 && bad >= 10, good + " / " + bad);

        // examples/ 는 오류 없이 읽힌다
        foreach (string f in Sorted(Path.Combine(root, "examples"), "*.gsd"))
        {
            string err = null;
            try
            {
                Gsd.Parse(File.ReadAllText(f));
            }
            catch (GsdException e)
            {
                err = e.Message;
            }
            Check("예시 " + Path.GetFileName(f), err == null, err);
            examples++;
        }

        // API
        {
            Check("TryParse 오류는 false", !Gsd.TryParse("zzz", out object v, out GsdException e) && v == null && e != null && e.Line == 1 && e.Column == 1);
            Check("TryParse 정상", Gsd.TryParse("@props\na:int = 1\n", out object ok, out GsdException none) && none == null
                && ok is Dictionary<string, object> d && d["a"] is long n && n == 1);
            Check("빈 글은 빈 객체", Gsd.Parse("") is Dictionary<string, object> empty && empty.Count == 0);
            Check("BOM·CRLF", Gsd.ToJson(Gsd.Parse("\ufeff@props\r\nx: str = a\r\n")) == "{\"x\":\"a\"}");
            Check("num 정수꼴은 long", Gsd.ToJson(Gsd.Parse("@props\n.: [num] = [1; 1.0; 1e3; 1.5; -0; 2e-7]")) == "[1,1,1000,1.5,0,2e-7]",
                Gsd.ToJson(Gsd.Parse("@props\n.: [num] = [1; 1.0; 1e3; 1.5; -0; 2e-7]")));
            object nums = Gsd.Parse("@props\n.: [num] = [1.5; 1e300; 123456789.125; 1e21; 0.000001]");
            Check("수 종류", ((List<object>)nums).All(x => x is double));
            Check("JS 수 글", Gsd.ToJson(nums) == "[1.5,1e+300,123456789.125,1e+21,0.000001]", Gsd.ToJson(nums));
            Check("큰 수는 오류", !Gsd.TryParse("@props\nx: num = 1e999", out _, out GsdException big) && big.Line == 2);
            var tree = (Dictionary<string, object>)Gsd.Parse("@sheet a key=id\nid:int | n:str\n7 | x\n\n@sheet a.b\n^ | v:int\n7 | 1\n");
            Check("key= 가 정수 열이면 글로 견준다", Gsd.ToJson(tree) == "{\"a\":[{\"id\":7,\"n\":\"x\",\"b\":[{\"v\":1}]}]}", Gsd.ToJson(tree));
            Check("ToJson indent", Gsd.ToJson(Gsd.Parse("@props\na: [int] = [1]"), true) == "{\n  \"a\": [\n    1\n  ]\n}");
            Check("ToJson 짝 없는 서로게이트", Gsd.ToJson("\ud800") == "\"\\ud800\"");
            Check("GsdException 메시지", new GsdException(3, 2, "까닭").Message == "줄 3:칸 2 — 까닭");
        }

        Console.WriteLine("표본 " + good + "개 · 틀린 표본 " + bad + "개 · 예시 " + examples + "개");
        if (failures == 0)
        {
            Console.WriteLine("gsd-csharp: OK (" + count + "건)");
            return 0;
        }
        Console.WriteLine("gsd-csharp: 실패 " + failures + " / " + count);
        return 1;
    }
}

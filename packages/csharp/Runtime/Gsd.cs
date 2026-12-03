namespace GsdFormat
{
    /// <summary>
    /// GSD 읽기 (명세 SPEC.md). 읽으면 JSON 을 읽은 것과 같은 값 트리가 나온다:
    /// <list type="bullet">
    /// <item>객체 → <c>Dictionary&lt;string, object&gt;</c> (키는 글에 적힌 차례)</item>
    /// <item>배열 → <c>List&lt;object&gt;</c></item>
    /// <item>글 → <c>string</c>, 참거짓 → <c>bool</c>, null → <c>null</c></item>
    /// <item>수 → 정수값이면 <c>long</c> (안전 범위 ±2^53-1), 아니면 <c>double</c></item>
    /// </list>
    /// <c>@enum</c> <c>@ref</c> <c>@doc</c> 지시문은 문법만 확인하고 값 트리에는 넣지 않는다 (Rust·Lua 읽기와 같다).
    /// 쓰기(정규 출력)는 없다 — TS 구현(@gsd/core)에만 있다.
    /// </summary>
    public static class Gsd
    {
        /// <summary>GSD 글을 읽어 값 트리로. 틀리면 <see cref="GsdException"/> (줄 번호는 1부터).</summary>
        public static object Parse(string text)
        {
            return new GsdParser().Run(text);
        }

        /// <summary>던지지 않는 <see cref="Parse"/>. 틀리면 false 와 <paramref name="error"/>.</summary>
        public static bool TryParse(string text, out object value, out GsdException error)
        {
            try
            {
                value = Parse(text);
                error = null;
                return true;
            }
            catch (GsdException e)
            {
                value = null;
                error = e;
                return false;
            }
        }

        /// <summary>
        /// 값 트리를 JSON 글로 (살펴보기·시험용). 키는 트리의 차례 그대로, 수는 JS 의 <c>String(n)</c> 처럼.
        /// TS 쓰기와 글자까지 같다고 보장하지 않는다.
        /// </summary>
        public static string ToJson(object tree, bool indent = false)
        {
            return JsonText.Write(tree, indent);
        }
    }
}

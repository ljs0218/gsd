using System;

namespace GsdFormat
{
    /// <summary>
    /// GSD 읽기 오류. <see cref="Line"/> 은 1부터 세는 줄 번호, <see cref="Column"/> 은 1부터 세는 칸
    /// (UTF-16 글자 단위, 모르면 0). <see cref="Reason"/> 은 까닭만 담은 한국어 글이다.
    /// </summary>
    public sealed class GsdException : Exception
    {
        public int Line { get; }
        public int Column { get; }
        public string Reason { get; }

        public GsdException(int line, int column, string reason)
            : base(column > 0 ? "줄 " + line + ":칸 " + column + " — " + reason : "줄 " + line + " — " + reason)
        {
            Line = line;
            Column = column;
            Reason = reason;
        }
    }
}

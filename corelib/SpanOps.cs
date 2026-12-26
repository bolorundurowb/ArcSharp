using System.Collections.Generic;

namespace System;

// These stay extensions so a Span<object> or ReadOnlySpan<object> can still be
// used for covariance. Lowering specialises every method of a used type, and
// ElementEquality rejects object elements.
public static class SpanOps
{
    public static bool SequenceEqual<T>(this Span<T> span, ReadOnlySpan<T> other) =>
        SequenceEqual(span.AsReadOnly(), other);

    public static bool SequenceEqual<T>(this ReadOnlySpan<T> span, ReadOnlySpan<T> other)
    {
        if (span.Length != other.Length)
        {
            return false;
        }

        for (int i = 0; i < span.Length; i++)
        {
            if (!ElementEquality.AreEqual(span[i], other[i]))
            {
                return false;
            }
        }

        return true;
    }

    public static int IndexOf<T>(this Span<T> span, T value) => IndexOf(span.AsReadOnly(), value);

    public static int IndexOf<T>(this ReadOnlySpan<T> span, T value)
    {
        for (int i = 0; i < span.Length; i++)
        {
            if (ElementEquality.AreEqual(span[i], value))
            {
                return i;
            }
        }

        return -1;
    }
}

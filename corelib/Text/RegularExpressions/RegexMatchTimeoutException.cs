namespace System.Text.RegularExpressions
{
    public class RegexMatchTimeoutException : TimeoutException
    {
        public RegexMatchTimeoutException() : base("The RegEx engine has timed out while trying to match a pattern.")
        {
        }

        public RegexMatchTimeoutException(string message) : base(message)
        {
        }
    }
}

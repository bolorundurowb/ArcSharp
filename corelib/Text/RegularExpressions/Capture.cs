namespace System.Text.RegularExpressions
{
    public class Capture
    {
        internal Capture(string text, int index, int length)
        {
            Index = index;
            Length = length;
            Value = length == 0 ? "" : text.Substring(index, length);
        }

        public int Index { get; }

        public int Length { get; }

        public string Value { get; }

        public override string ToString() => Value;
    }

    public class Group : Capture
    {
        private readonly Capture[] _captures;

        internal Group(string text, int index, int length, bool success, Capture[] captures)
            : base(success ? text : "", success ? index : 0, success ? length : 0)
        {
            Success = success;
            _captures = captures ?? new Capture[0];
        }

        public bool Success { get; }

        public Capture[] Captures => _captures;
    }

    public class GroupCollection
    {
        private readonly Group[] _groups;
        private readonly string[] _names;

        internal GroupCollection(Group[] groups, string[] names)
        {
            _groups = groups;
            _names = names;
        }

        public int Count => _groups.Length;

        public Group this[int index]
        {
            get
            {
                if (index < 0 || index >= _groups.Length)
                {
                    return new Group("", 0, 0, false, new Capture[0]);
                }

                return _groups[index];
            }
        }

        public Group this[string name]
        {
            get
            {
                if (name == null)
                {
                    throw new ArgumentNullException("name");
                }

                for (int i = 0; i < _names.Length; i++)
                {
                    if (string.Equals(_names[i], name))
                    {
                        return this[i];
                    }
                }

                return new Group("", 0, 0, false, new Capture[0]);
            }
        }
    }

    public class Match : Group
    {
        private readonly GroupCollection _groups;

        internal Match(string text, int index, int length, bool success, GroupCollection groups)
            : base(text, index, length, success, success ? OneCapture(text, index, length) : new Capture[0])
        {
            _groups = groups ?? new GroupCollection(new Group[0], new string[0]);
        }

        public static Match Empty => new Match("", 0, 0, false, new GroupCollection(new Group[0], new string[0]));

        public GroupCollection Groups => _groups;

        private static Capture[] OneCapture(string text, int index, int length)
        {
            var captures = new Capture[1];
            captures[0] = new Capture(text, index, length);
            return captures;
        }
    }
}

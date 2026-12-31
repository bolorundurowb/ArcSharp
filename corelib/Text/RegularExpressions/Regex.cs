using System.Collections.Generic;
using System.Diagnostics;

namespace System.Text.RegularExpressions
{
    public class Regex
    {
        public static readonly TimeSpan InfiniteMatchTimeout = TimeSpan.FromMilliseconds(-1);

        private readonly string _pattern;
        private readonly RegexOptions _options;
        private readonly TimeSpan _matchTimeout;
        private readonly Node[] _nodes;
        private readonly int _root;
        private readonly string[] _groupNames;
        private readonly int _groupCount;

        public Regex(string pattern) : this(pattern, RegexOptions.None, InfiniteMatchTimeout)
        {
        }

        public Regex(string pattern, RegexOptions options) : this(pattern, options, InfiniteMatchTimeout)
        {
        }

        public Regex(string pattern, RegexOptions options, TimeSpan matchTimeout)
        {
            if (pattern == null)
            {
                throw new ArgumentNullException("pattern");
            }

            if (matchTimeout != InfiniteMatchTimeout && matchTimeout.Ticks <= 0)
            {
                throw new ArgumentOutOfRangeException("matchTimeout");
            }

            _pattern = pattern;
            _options = options;
            _matchTimeout = matchTimeout;
            var parser = new Parser(pattern, options);
            _root = parser.Parse();
            _nodes = parser.Nodes;
            _groupNames = parser.GroupNames;
            _groupCount = parser.GroupCount;
        }

        public TimeSpan MatchTimeout => _matchTimeout;

        public RegexOptions Options => _options;

        public override string ToString() => _pattern;

        public static bool IsMatch(string input, string pattern) => new Regex(pattern).IsMatch(input);

        public static Match Match(string input, string pattern) => new Regex(pattern).Match(input);

        public static Match[] Matches(string input, string pattern) => new Regex(pattern).Matches(input);

        public static string Replace(string input, string pattern, string replacement) => new Regex(pattern).Replace(input, replacement);

        public static string[] Split(string input, string pattern) => new Regex(pattern).Split(input);

        public bool IsMatch(string input) => Match(input).Success;

        public Match Match(string input) => Match(input, 0);

        public Match Match(string input, int startat)
        {
            if (input == null)
            {
                throw new ArgumentNullException("input");
            }

            if (startat < 0 || startat > input.Length)
            {
                throw new ArgumentOutOfRangeException("startat");
            }

            var engine = new Engine(this, input);
            return engine.Find(startat);
        }

        public Match[] Matches(string input)
        {
            if (input == null)
            {
                throw new ArgumentNullException("input");
            }

            var found = new List<Match>();
            int start = 0;
            while (start <= input.Length)
            {
                Match match = Match(input, start);
                if (!match.Success)
                {
                    break;
                }

                found.Add(match);
                start = match.Index + (match.Length == 0 ? 1 : match.Length);
            }

            var result = new Match[found.Count];
            for (int i = 0; i < found.Count; i++)
            {
                result[i] = found[i];
            }

            return result;
        }

        public string Replace(string input, string replacement)
        {
            if (input == null)
            {
                throw new ArgumentNullException("input");
            }

            if (replacement == null)
            {
                throw new ArgumentNullException("replacement");
            }

            Match[] matches = Matches(input);
            if (matches.Length == 0)
            {
                return input;
            }

            var builder = new StringBuilder();
            int cursor = 0;
            for (int i = 0; i < matches.Length; i++)
            {
                Match match = matches[i];
                if (match.Index > cursor)
                {
                    builder.Append(input.Substring(cursor, match.Index - cursor));
                }

                builder.Append(Expand(replacement, match));
                cursor = match.Index + match.Length;
            }

            if (cursor < input.Length)
            {
                builder.Append(input.Substring(cursor));
            }

            return builder.ToString();
        }

        public string[] Split(string input)
        {
            if (input == null)
            {
                throw new ArgumentNullException("input");
            }

            Match[] matches = Matches(input);
            var parts = new List<string>();
            int cursor = 0;
            for (int i = 0; i < matches.Length; i++)
            {
                Match match = matches[i];
                parts.Add(input.Substring(cursor, match.Index - cursor));
                cursor = match.Index + match.Length;
            }

            parts.Add(input.Substring(cursor));
            var result = new string[parts.Count];
            for (int i = 0; i < parts.Count; i++)
            {
                result[i] = parts[i];
            }

            return result;
        }

        private static string Expand(string replacement, Match match)
        {
            var builder = new StringBuilder();
            for (int i = 0; i < replacement.Length; i++)
            {
                if (replacement[i] != '$' || i + 1 >= replacement.Length)
                {
                    builder.Append(replacement[i]);
                    continue;
                }

                char next = replacement[i + 1];
                if (next == '$')
                {
                    builder.Append('$');
                    i++;
                }
                else if (next == '&')
                {
                    builder.Append(match.Value);
                    i++;
                }
                else if (next >= '0' && next <= '9')
                {
                    int group = next - '0';
                    builder.Append(match.Groups[group].Value);
                    i++;
                }
                else
                {
                    builder.Append('$');
                }
            }

            return builder.ToString();
        }

        private struct Frame
        {
            internal int Kind;
            internal int Node;
            internal int ChildIndex;
            internal int Next;
            internal int GroupStart;
            internal int Taken;
            internal int QuantStart;
        }

        private sealed class Engine
        {
            private readonly Regex _regex;
            private readonly string _input;
            private readonly int[] _starts;
            private readonly int[] _ends;
            private readonly Stopwatch _watch;
            private Frame[] _frames;
            private int _frameCount;
            private int _steps;

            internal Engine(Regex regex, string input)
            {
                _regex = regex;
                _input = input;
                _starts = new int[regex._groupCount];
                _ends = new int[regex._groupCount];
                _watch = regex._matchTimeout != InfiniteMatchTimeout ? Stopwatch.StartNew() : null;
                _frames = new Frame[16];
            }

            internal Match Find(int startat)
            {
                for (int i = startat; i <= _input.Length; i++)
                {
                    ClearGroups();
                    _frameCount = 0;
                    int end = MatchCont(_regex._root, i, -1);
                    if (end >= 0)
                    {
                        return Build(i, end, true);
                    }
                }

                return Build(0, 0, false);
            }

            private Match Build(int index, int end, bool success)
            {
                var groups = new Group[_regex._groupCount];
                for (int i = 0; i < groups.Length; i++)
                {
                    bool groupSuccess = success && _starts[i] >= 0;
                    int groupIndex = groupSuccess ? _starts[i] : 0;
                    int groupLength = groupSuccess ? _ends[i] - _starts[i] : 0;
                    groups[i] = new Group(_input, groupIndex, groupLength, groupSuccess, Captures(groupSuccess, groupIndex, groupLength));
                }

                if (success)
                {
                    groups[0] = new Group(_input, index, end - index, true, Captures(true, index, end - index));
                }

                return new Match(_input, index, success ? end - index : 0, success, new GroupCollection(groups, _regex._groupNames));
            }

            private Capture[] Captures(bool success, int index, int length)
            {
                if (!success)
                {
                    return new Capture[0];
                }

                var captures = new Capture[1];
                captures[0] = new Capture(_input, index, length);
                return captures;
            }

            private void ClearGroups()
            {
                for (int i = 0; i < _starts.Length; i++)
                {
                    _starts[i] = -1;
                    _ends[i] = -1;
                }
            }

            private Node NodeAt(int node)
            {
                return _regex._nodes[node];
            }

            private static Frame MakeFrame(int kind, int node, int childIndex, int next, int groupStart, int taken, int quantStart)
            {
                Frame frame = new Frame();
                frame.Kind = kind;
                frame.Node = node;
                frame.ChildIndex = childIndex;
                frame.Next = next;
                frame.GroupStart = groupStart;
                frame.Taken = taken;
                frame.QuantStart = quantStart;
                return frame;
            }

            private int Push(Frame frame)
            {
                if (_frameCount == _frames.Length)
                {
                    var grown = new Frame[_frames.Length * 2];
                    for (int i = 0; i < _frames.Length; i++)
                    {
                        grown[i] = _frames[i];
                    }

                    _frames = grown;
                }

                _frames[_frameCount] = frame;
                return _frameCount++;
            }

            private int MatchCont(int nodeIndex, int index, int cont)
            {
                Tick();
                if (nodeIndex < 0)
                {
                    return Continue(index, cont);
                }

                Node node = NodeAt(nodeIndex);
                switch (node.Kind)
                {
                    case NodeKind.Empty:
                        return Continue(index, cont);
                    case NodeKind.Literal:
                        int literal = MatchLiteral(node, index);
                        return literal < 0 ? -1 : Continue(literal, cont);
                    case NodeKind.Any:
                        int any = MatchAny(node, index);
                        return any < 0 ? -1 : Continue(any, cont);
                    case NodeKind.Class:
                        int cls = MatchClass(node, index);
                        return cls < 0 ? -1 : Continue(cls, cont);
                    case NodeKind.AnchorStart:
                        return IsStart(index) ? Continue(index, cont) : -1;
                    case NodeKind.AnchorEnd:
                        return IsEnd(index) ? Continue(index, cont) : -1;
                    case NodeKind.Concat:
                        return MatchCont(node.Children[0], index, Push(MakeFrame(1, nodeIndex, 1, cont, 0, 0, 0)));
                    case NodeKind.Alternate:
                        int left = MatchCont(node.Left, index, cont);
                        return left >= 0 ? left : MatchCont(node.Right, index, cont);
                    case NodeKind.Quantifier:
                        return MatchQuantified(nodeIndex, index, 0, cont);
                    case NodeKind.Group:
                        return MatchGroup(nodeIndex, index, cont);
                    default:
                        return -1;
                }
            }

            private int Continue(int index, int cont)
            {
                if (cont < 0)
                {
                    return index;
                }

                Frame frame = _frames[cont];
                if (frame.Kind == 3)
                {
                    Node quant = NodeAt(frame.Node);
                    if (index <= frame.QuantStart)
                    {
                        if (frame.Taken < quant.Min)
                        {
                            return MatchQuantified(frame.Node, index, frame.Taken, frame.Next);
                        }

                        return Continue(index, frame.Next);
                    }

                    return MatchQuantified(frame.Node, index, frame.Taken, frame.Next);
                }

                if (frame.Kind == 2)
                {
                    Node group = NodeAt(frame.Node);
                    int savedStart = group.GroupIndex >= 0 ? _starts[group.GroupIndex] : -1;
                    int savedEnd = group.GroupIndex >= 0 ? _ends[group.GroupIndex] : -1;
                    if (group.GroupIndex >= 0)
                    {
                        _starts[group.GroupIndex] = frame.GroupStart;
                        _ends[group.GroupIndex] = index;
                    }

                    int result = Continue(index, frame.Next);
                    if (result < 0 && group.GroupIndex >= 0)
                    {
                        _starts[group.GroupIndex] = savedStart;
                        _ends[group.GroupIndex] = savedEnd;
                    }

                    return result;
                }

                Node concat = NodeAt(frame.Node);
                if (concat.Children == null || frame.ChildIndex >= concat.Children.Length)
                {
                    return Continue(index, frame.Next);
                }

                return MatchCont(concat.Children[frame.ChildIndex], index, Push(MakeFrame(1, frame.Node, frame.ChildIndex + 1, frame.Next, 0, 0, 0)));
            }

            private int MatchLiteral(Node node, int index)
            {
                if (index >= _input.Length)
                {
                    return -1;
                }

                return Same(_input[index], node.Char) ? index + 1 : -1;
            }

            private int MatchAny(Node node, int index)
            {
                if (index >= _input.Length)
                {
                    return -1;
                }

                if ((_regex._options & RegexOptions.Singleline) == 0 && _input[index] == '\n')
                {
                    return -1;
                }

                return index + 1;
            }

            private int MatchClass(Node node, int index)
            {
                if (index >= _input.Length)
                {
                    return -1;
                }

                bool hit = node.ClassContains(_input[index], (_regex._options & RegexOptions.IgnoreCase) != 0);
                return hit != node.Negate ? index + 1 : -1;
            }

            private int MatchQuantified(int nodeIndex, int index, int taken, int cont)
            {
                Node node = NodeAt(nodeIndex);
                if (node.Max < 0 || taken < node.Max)
                {
                    int more = MatchCont(node.Left, index, Push(MakeFrame(3, nodeIndex, 0, cont, 0, taken + 1, index)));
                    if (more >= 0)
                    {
                        return more;
                    }
                }

                return taken >= node.Min ? Continue(index, cont) : -1;
            }

            private int MatchGroup(int nodeIndex, int index, int cont)
            {
                Node node = NodeAt(nodeIndex);
                int savedStart = node.GroupIndex >= 0 ? _starts[node.GroupIndex] : -1;
                int savedEnd = node.GroupIndex >= 0 ? _ends[node.GroupIndex] : -1;
                int end = MatchCont(node.Left, index, Push(MakeFrame(2, nodeIndex, 0, cont, index, 0, 0)));
                if (end < 0 && node.GroupIndex >= 0)
                {
                    _starts[node.GroupIndex] = savedStart;
                    _ends[node.GroupIndex] = savedEnd;
                }

                return end;
            }

            private bool IsStart(int index)
            {
                if (index == 0)
                {
                    return true;
                }

                return (_regex._options & RegexOptions.Multiline) != 0 && index > 0 && _input[index - 1] == '\n';
            }

            private bool IsEnd(int index)
            {
                if (index == _input.Length)
                {
                    return true;
                }

                return (_regex._options & RegexOptions.Multiline) != 0 && _input[index] == '\n';
            }

            private bool Same(char left, char right)
            {
                if (left == right)
                {
                    return true;
                }

                return (_regex._options & RegexOptions.IgnoreCase) != 0
                    && CharOps.ToUpperInvariant(left) == CharOps.ToUpperInvariant(right);
            }

            private void Tick()
            {
                _steps++;
                if (_steps > 2000)
                {
                    throw new RegexMatchTimeoutException();
                }

                if (_watch != null
                    && _watch.ElapsedMilliseconds > _regex._matchTimeout.Ticks / TimeSpan.TicksPerMillisecond)
                {
                    throw new RegexMatchTimeoutException();
                }
            }
        }

        private enum NodeKind
        {
            Empty,
            Literal,
            Any,
            Class,
            AnchorStart,
            AnchorEnd,
            Concat,
            Alternate,
            Quantifier,
            Group
        }

        private sealed class Node
        {
            internal NodeKind Kind;
            internal char Char;
            internal int Left;
            internal int Right;
            internal int[] Children;
            internal int Min;
            internal int Max;
            internal int GroupIndex;
            internal bool Negate;
            internal int ClassKind;
            internal char[] ClassChars;
            internal char[] RangeStarts;
            internal char[] RangeEnds;

            internal bool ClassContains(char value, bool ignoreCase)
            {
                if (ClassKind == 1)
                {
                    return CharOps.IsDigit(value);
                }

                if (ClassKind == 2)
                {
                    return value == '_' || CharOps.IsLetterOrDigit(value);
                }

                if (ClassKind == 3)
                {
                    return CharOps.IsWhiteSpace(value);
                }

                char probe = ignoreCase ? CharOps.ToUpperInvariant(value) : value;
                if (ClassChars != null)
                {
                    for (int i = 0; i < ClassChars.Length; i++)
                    {
                        char item = ignoreCase ? CharOps.ToUpperInvariant(ClassChars[i]) : ClassChars[i];
                        if (item == probe)
                        {
                            return true;
                        }
                    }
                }

                if (RangeStarts != null)
                {
                    for (int i = 0; i < RangeStarts.Length; i++)
                    {
                        char start = ignoreCase ? CharOps.ToUpperInvariant(RangeStarts[i]) : RangeStarts[i];
                        char end = ignoreCase ? CharOps.ToUpperInvariant(RangeEnds[i]) : RangeEnds[i];
                        if (probe >= start && probe <= end)
                        {
                            return true;
                        }
                    }
                }

                return false;
            }
        }

        private sealed class Parser
        {
            private readonly string _pattern;
            private readonly RegexOptions _options;
            private int _index;
            private int _groups;
            private readonly List<string> _names;
            private readonly List<Node> _nodes;

            internal Parser(string pattern, RegexOptions options)
            {
                _pattern = pattern;
                _options = options;
                _groups = 1;
                _names = new List<string>();
                _names.Add("0");
                _nodes = new List<Node>();
            }

            internal Node[] Nodes
            {
                get
                {
                    var nodes = new Node[_nodes.Count];
                    for (int i = 0; i < _nodes.Count; i++)
                    {
                        nodes[i] = _nodes[i];
                    }

                    return nodes;
                }
            }

            private int Add(Node node)
            {
                _nodes.Add(node);
                return _nodes.Count - 1;
            }

            internal int GroupCount => _groups;

            internal string[] GroupNames
            {
                get
                {
                    var names = new string[_names.Count];
                    for (int i = 0; i < _names.Count; i++)
                    {
                        names[i] = _names[i];
                    }

                    return names;
                }
            }

            internal int Parse()
            {
                int node = ParseAlternate();
                if (_index != _pattern.Length)
                {
                    throw new ArgumentException("Invalid pattern.");
                }

                return node;
            }

            private int ParseAlternate()
            {
                int left = ParseConcat();
                if (!Eat('|'))
                {
                    return left;
                }

                return Add(new Node { Kind = NodeKind.Alternate, Left = left, Right = ParseAlternate() });
            }

            private int ParseConcat()
            {
                var children = new List<int>();
                while (_index < _pattern.Length && _pattern[_index] != '|' && _pattern[_index] != ')')
                {
                    children.Add(ParseQuantified());
                }

                if (children.Count == 0)
                {
                    return Add(new Node { Kind = NodeKind.Empty, Left = -1, Right = -1 });
                }

                if (children.Count == 1)
                {
                    return children[0];
                }

                var indexes = new int[children.Count];
                for (int i = 0; i < children.Count; i++)
                {
                    indexes[i] = children[i];
                }

                return Add(new Node { Kind = NodeKind.Concat, Left = -1, Right = -1, Children = indexes });
            }

            private int ParseQuantified()
            {
                int atom = ParseAtom();
                if (_index >= _pattern.Length)
                {
                    return atom;
                }

                char c = _pattern[_index];
                int min = 1;
                int max = 1;
                if (c == '*')
                {
                    min = 0;
                    max = -1;
                    _index++;
                }
                else if (c == '+')
                {
                    min = 1;
                    max = -1;
                    _index++;
                }
                else if (c == '?')
                {
                    min = 0;
                    max = 1;
                    _index++;
                }
                else if (c == '{')
                {
                    ParseBounds(out min, out max);
                }
                else
                {
                    return atom;
                }

                if (_index < _pattern.Length && _pattern[_index] == '?')
                {
                    throw new ArgumentException("Lazy quantifiers are not supported.");
                }

                return Add(new Node { Kind = NodeKind.Quantifier, Left = atom, Right = -1, Min = min, Max = max });
            }

            private int ParseAtom()
            {
                if (_index >= _pattern.Length)
                {
                    throw new ArgumentException("Invalid pattern.");
                }

                char c = _pattern[_index++];
                if (c == '.')
                {
                    return Add(new Node { Kind = NodeKind.Any, Left = -1, Right = -1 });
                }

                if (c == '^')
                {
                    return Add(new Node { Kind = NodeKind.AnchorStart, Left = -1, Right = -1 });
                }

                if (c == '$')
                {
                    return Add(new Node { Kind = NodeKind.AnchorEnd, Left = -1, Right = -1 });
                }

                if (c == '(')
                {
                    return ParseGroup();
                }

                if (c == '[')
                {
                    return ParseClass();
                }

                if (c == '\\')
                {
                    return ParseEscape();
                }

                if (c == ')' || c == '*' || c == '+' || c == '?' || c == '{')
                {
                    throw new ArgumentException("Invalid pattern.");
                }

                return Add(new Node { Kind = NodeKind.Literal, Char = c, Left = -1, Right = -1 });
            }

            private int ParseGroup()
            {
                int groupIndex = -1;
                string name = null;
                bool capturing = true;
                if (Eat('?'))
                {
                    if (Eat(':'))
                    {
                        capturing = false;
                    }
                    else if (Eat('<'))
                    {
                        name = ParseName();
                        if (!Eat('>'))
                        {
                            throw new ArgumentException("Invalid named group.");
                        }
                    }
                    else
                    {
                        throw new ArgumentException("Unsupported group construct.");
                    }
                }

                if (capturing)
                {
                    groupIndex = _groups++;
                    _names.Add(name ?? groupIndex.ToString());
                }

                int body = ParseAlternate();
                if (!Eat(')'))
                {
                    throw new ArgumentException("Unterminated group.");
                }

                return Add(new Node { Kind = NodeKind.Group, Left = body, Right = -1, GroupIndex = groupIndex });
            }

            private int ParseClass()
            {
                bool negate = Eat('^');
                var chars = new List<char>();
                var starts = new List<char>();
                var ends = new List<char>();
                bool first = true;
                while (_index < _pattern.Length && (_pattern[_index] != ']' || first))
                {
                    first = false;
                    char start = ReadClassChar();
                    if (_index < _pattern.Length && _pattern[_index] == '-' && _index + 1 < _pattern.Length && _pattern[_index + 1] != ']')
                    {
                        _index++;
                        char end = ReadClassChar();
                        starts.Add(start);
                        ends.Add(end);
                    }
                    else
                    {
                        chars.Add(start);
                    }
                }

                if (!Eat(']'))
                {
                    throw new ArgumentException("Unterminated character class.");
                }

                return Add(new Node
                {
                    Kind = NodeKind.Class,
                    Left = -1,
                    Right = -1,
                    Negate = negate,
                    ClassChars = ToCharArray(chars),
                    RangeStarts = ToCharArray(starts),
                    RangeEnds = ToCharArray(ends)
                });
            }

            private int ParseEscape()
            {
                if (_index >= _pattern.Length)
                {
                    throw new ArgumentException("Invalid escape.");
                }

                char c = _pattern[_index++];
                if (c == 'd' || c == 'D' || c == 'w' || c == 'W' || c == 's' || c == 'S')
                {
                    return ClassEscape(c);
                }

                if (c == 't')
                {
                    return Add(new Node { Kind = NodeKind.Literal, Char = '\t', Left = -1, Right = -1 });
                }

                if (c == 'n')
                {
                    return Add(new Node { Kind = NodeKind.Literal, Char = '\n', Left = -1, Right = -1 });
                }

                if (c == 'r')
                {
                    return Add(new Node { Kind = NodeKind.Literal, Char = '\r', Left = -1, Right = -1 });
                }

                if (c >= '1' && c <= '9')
                {
                    throw new ArgumentException("Backreferences are not supported.");
                }

                return Add(new Node { Kind = NodeKind.Literal, Char = c, Left = -1, Right = -1 });
            }

            private int ClassEscape(char kind)
            {
                int classKind = kind == 'd' || kind == 'D' ? 1 : kind == 'w' || kind == 'W' ? 2 : 3;
                return Add(new Node
                {
                    Kind = NodeKind.Class,
                    Left = -1,
                    Right = -1,
                    Negate = kind == 'D' || kind == 'W' || kind == 'S',
                    ClassKind = classKind
                });
            }

            private void ParseBounds(out int min, out int max)
            {
                _index++;
                min = ParseNumber();
                max = min;
                if (Eat(','))
                {
                    max = _index < _pattern.Length && _pattern[_index] != '}' ? ParseNumber() : -1;
                }

                if (!Eat('}'))
                {
                    throw new ArgumentException("Invalid quantifier.");
                }
            }

            private int ParseNumber()
            {
                if (_index >= _pattern.Length || _pattern[_index] < '0' || _pattern[_index] > '9')
                {
                    throw new ArgumentException("Invalid quantifier.");
                }

                int value = 0;
                while (_index < _pattern.Length && _pattern[_index] >= '0' && _pattern[_index] <= '9')
                {
                    value = value * 10 + (_pattern[_index] - '0');
                    _index++;
                }

                return value;
            }

            private string ParseName()
            {
                int start = _index;
                while (_index < _pattern.Length && _pattern[_index] != '>')
                {
                    _index++;
                }

                if (_index == start)
                {
                    throw new ArgumentException("Invalid named group.");
                }

                return _pattern.Substring(start, _index - start);
            }

            private char ReadClassChar()
            {
                if (_index >= _pattern.Length)
                {
                    throw new ArgumentException("Unterminated character class.");
                }

                char c = _pattern[_index++];
                if (c != '\\')
                {
                    return c;
                }

                if (_index >= _pattern.Length)
                {
                    throw new ArgumentException("Invalid escape.");
                }

                return _pattern[_index++];
            }

            private bool Eat(char c)
            {
                if (_index < _pattern.Length && _pattern[_index] == c)
                {
                    _index++;
                    return true;
                }

                return false;
            }

            private static char[] ToCharArray(List<char> values)
            {
                var result = new char[values.Count];
                for (int i = 0; i < values.Count; i++)
                {
                    result[i] = values[i];
                }

                return result;
            }

            private static char[] OneChar(char value)
            {
                var result = new char[1];
                result[0] = value;
                return result;
            }

            private static char[] ThreeChars(char a, char b, char c)
            {
                var result = new char[3];
                result[0] = a;
                result[1] = b;
                result[2] = c;
                return result;
            }

            private static char[] FourChars(char a, char b, char c, char d)
            {
                var result = new char[4];
                result[0] = a;
                result[1] = b;
                result[2] = c;
                result[3] = d;
                return result;
            }
        }
    }
}

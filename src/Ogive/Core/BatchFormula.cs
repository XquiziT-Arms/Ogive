using System.Globalization;

namespace Ogive.Core;

/// <summary>Why a formula did not read. The text the user sees is <c>Batch.Formula.&lt;code&gt;</c> (see <see cref="FormulaProblem.Text"/>).</summary>
public enum FormulaError
{
    Empty, TooLong, TooManyTokens, TooDeep, BadCharacter, BadNumber, UnknownName, UnknownFunction, ArgumentCount,
    Expected, Unexpected, NoName, NameTooLong, NoEquals, TooMany, SameName,
}

/// <summary>A formula that did not read: what, where (1-based character in the expression, 0 when it is about the whole
/// line) and the word it is about. <see cref="Line"/> is the line of a formula list (0 for one formula).</summary>
public sealed record FormulaProblem(FormulaError Error, int Position, string Word, int Line = 0)
{
    /// <summary>The problem in the language in use, with its line and place.</summary>
    public string Text
    {
        get
        {
            string what = Loc.F("Batch.Formula." + Error, Word, Format.Number(BatchFormula.MaxLength, 0), Format.Number(BatchFormula.MaxDepth, 0),
                Format.Number(BatchFormula.MaxFormulas, 0), Format.Number(BatchFormula.MaxNameLength, 0));
            string at = Position > 0 ? Loc.F("Batch.AtCharacter", Format.Number(Position, 0)) + " " : "";
            return Line > 0 ? Loc.F("Batch.OnLine", Format.Number(Line, 0)) + " " + at + what : at + what;
        }
    }
}

/// <summary>A user's formula column of the batch results table, such as velocity per grain
/// (<c>velocity / charge</c>). A small arithmetic language read by its own tokenizer and recursive-descent parser into a
/// tree of numbers, names, operators and a fixed list of functions, then worked out over doubles. Nothing in it is ever
/// run as code: no reflection, no compiler, no eval, no file or process. Names are only the batch's own numbers, known when
/// the formula is read; an unknown name is a problem, never looked up anywhere else. Limits keep a formula small:
/// <see cref="MaxLength"/> characters, <see cref="MaxTokens"/> tokens, <see cref="MaxDepth"/> levels of nesting. A result
/// that is not a finite number (a division by 0, the root of a negative) is NaN, an empty cell.</summary>
public sealed class BatchFormula
{
    public const int MaxLength = 500, MaxTokens = 200, MaxDepth = 32, MaxFormulas = 20, MaxNameLength = 40;

    /// <summary>The functions a formula may call, with how many arguments each takes.</summary>
    public static readonly IReadOnlyDictionary<string, (int Min, int Max)> Functions = new Dictionary<string, (int, int)>(StringComparer.OrdinalIgnoreCase)
    {
        ["abs"] = (1, 1), ["sqrt"] = (1, 1), ["min"] = (2, 8), ["max"] = (2, 8), ["round"] = (1, 2), ["floor"] = (1, 1),
        ["ceil"] = (1, 1), ["ln"] = (1, 1), ["log10"] = (1, 1), ["exp"] = (1, 1),
    };

    readonly Node _root;

    BatchFormula(string name, string expression, Node root, IReadOnlyList<string> uses)
    {
        Name = name;
        Expression = expression;
        _root = root;
        Uses = uses;
    }

    /// <summary>The column's heading ("" for a formula read on its own).</summary>
    public string Name { get; }
    /// <summary>The expression as typed (trimmed).</summary>
    public string Expression { get; }
    /// <summary>The names it uses, each once, lower case, in the order first used.</summary>
    public IReadOnlyList<string> Uses { get; }

    /// <summary>Reads one expression over the names in <paramref name="names"/> (compared without case).</summary>
    public static BatchFormula? Parse(string? expression, IReadOnlyCollection<string> names, out FormulaProblem? problem) =>
        Parse("", expression, names, out problem);

    static BatchFormula? Parse(string name, string? expression, IReadOnlyCollection<string> names, out FormulaProblem? problem)
    {
        string text = (expression ?? "").Trim();
        problem = null;
        if (text.Length == 0) { problem = new(FormulaError.Empty, 0, ""); return null; }
        if (text.Length > MaxLength) { problem = new(FormulaError.TooLong, 0, ""); return null; }
        try
        {
            var tokens = Tokenize(text);
            var known = new HashSet<string>(names.Select(n => n.ToLowerInvariant()), StringComparer.Ordinal);
            var p = new Parser(tokens, known);
            var root = p.Expression(0);
            if (p.Peek.Kind != TokenKind.End) throw new Problem(FormulaError.Unexpected, p.Peek);
            return new BatchFormula(name, text, root, p.Uses);
        }
        catch (Problem e) { problem = e.What; return null; }
    }

    /// <summary>Reads a formula list: one <c>name = expression</c> per line; blank lines and lines starting with # are
    /// skipped. Each problem names its line. Up to <see cref="MaxFormulas"/> formulas; the names are the columns' headings
    /// and must differ (without case) from each other and from <paramref name="taken"/> (the table's own columns).</summary>
    public static IReadOnlyList<BatchFormula> ParseList(string? text, IReadOnlyCollection<string> names, out IReadOnlyList<FormulaProblem> problems,
        IReadOnlyCollection<string>? taken = null)
    {
        var list = new List<BatchFormula>();
        var found = new List<FormulaProblem>();
        var seen = new HashSet<string>(taken ?? [], StringComparer.OrdinalIgnoreCase);
        var lines = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            int n = i + 1;
            if (line.Length == 0 || line[0] == '#') continue;
            if (list.Count + found.Count >= MaxFormulas) { found.Add(new(FormulaError.TooMany, 0, "", n)); break; }
            int eq = line.IndexOf('=');
            if (eq < 0) { found.Add(new(FormulaError.NoEquals, 0, Clip(line), n)); continue; }
            string name = line[..eq].Trim();
            if (name.Length == 0) { found.Add(new(FormulaError.NoName, 0, "", n)); continue; }
            if (name.Length > MaxNameLength) { found.Add(new(FormulaError.NameTooLong, 0, Clip(name), n)); continue; }
            if (name.Any(char.IsControl)) { found.Add(new(FormulaError.BadCharacter, 0, "", n)); continue; }
            if (!seen.Add(name)) { found.Add(new(FormulaError.SameName, 0, name, n)); continue; }
            var f = Parse(name, line[(eq + 1)..], names, out var problem);
            if (f != null) list.Add(f);
            else found.Add(problem! with { Line = n });
        }
        problems = found;
        return list;
    }

    static string Clip(string s) => s.Length <= MaxNameLength ? s : s[..MaxNameLength] + "…";

    /// <summary>The formula worked out with the names' values (a name missing from <paramref name="values"/>, or any step
    /// that is not a finite number, makes the whole result NaN).</summary>
    public double Evaluate(IReadOnlyDictionary<string, double> values)
    {
        double v = _root.Eval(values);
        return double.IsFinite(v) ? v : double.NaN;
    }

    /// <summary>The list as it is typed back (the recipe keeps this text).</summary>
    public static string Text(IEnumerable<BatchFormula> formulas) => string.Join("\n", formulas.Select(f => f.Name + " = " + f.Expression));

    // ── the tokenizer ────────────────────────────────────────────────────────────────────────────────────────────

    enum TokenKind { Number, Name, Op, End }

    readonly record struct Token(TokenKind Kind, string Text, double Value, int Position);

    sealed class Problem(FormulaError error, int position, string word) : Exception
    {
        public Problem(FormulaError error, Token t) : this(error, t.Position, t.Kind == TokenKind.End ? "" : t.Text) { }
        public FormulaProblem What { get; } = new(error, position, word);
    }

    static List<Token> Tokenize(string s)
    {
        var tokens = new List<Token>();
        int i = 0;
        while (i < s.Length)
        {
            char c = s[i];
            if (c is ' ' or '\t') { i++; continue; }
            if (tokens.Count >= MaxTokens) throw new Problem(FormulaError.TooManyTokens, i + 1, "");
            if (c is >= '0' and <= '9' || c == '.' && i + 1 < s.Length && s[i + 1] is >= '0' and <= '9')
            {
                int start = i;
                while (i < s.Length && (s[i] is >= '0' and <= '9' || s[i] == '.')) i++;
                if (i < s.Length && s[i] is 'e' or 'E')
                {
                    int e = i + 1;
                    if (e < s.Length && s[e] is '+' or '-') e++;
                    if (e < s.Length && s[e] is >= '0' and <= '9')
                    {
                        i = e;
                        while (i < s.Length && s[i] is >= '0' and <= '9') i++;
                    }
                }
                string num = s[start..i];
                if (!double.TryParse(num, NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out double v)
                    || !double.IsFinite(v))
                    throw new Problem(FormulaError.BadNumber, start + 1, num);
                // "1.2.3" reads as far as it can and then stops: the rest is not a number
                if (num.Count(ch => ch == '.') > 1) throw new Problem(FormulaError.BadNumber, start + 1, num);
                tokens.Add(new(TokenKind.Number, num, v, start + 1));
                continue;
            }
            if (c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or '_')
            {
                int start = i;
                while (i < s.Length && s[i] is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_') i++;
                tokens.Add(new(TokenKind.Name, s[start..i], 0, start + 1));
                continue;
            }
            if (c is '+' or '-' or '*' or '/' or '^' or '(' or ')' or ',')
            {
                tokens.Add(new(TokenKind.Op, c.ToString(), 0, i + 1));
                i++;
                continue;
            }
            // the multiplication and minus signs people paste
            if (c is '×' or '·' or '−' or '÷')
            {
                tokens.Add(new(TokenKind.Op, c switch { '×' or '·' => "*", '−' => "-", _ => "/" }, 0, i + 1));
                i++;
                continue;
            }
            throw new Problem(FormulaError.BadCharacter, i + 1, char.IsControl(c) || char.IsSurrogate(c) ? "" : c.ToString());
        }
        tokens.Add(new(TokenKind.End, "", 0, s.Length + 1));
        return tokens;
    }

    // ── the parser: expression := term (± term)*, term := unary (×/÷ unary)*, unary := −unary | power,
    //    power := primary (^ unary)?, primary := number | name | function(args) | (expression) ─────────────────────

    sealed class Parser(List<Token> tokens, HashSet<string> known)
    {
        int _at;
        public readonly List<string> Uses = [];
        public Token Peek => tokens[_at];
        Token Next() => tokens[_at++];
        bool IsOp(string op) => Peek.Kind == TokenKind.Op && Peek.Text == op;

        static void Deeper(int depth, Token t)
        {
            if (depth > MaxDepth) throw new Problem(FormulaError.TooDeep, t.Position, "");
        }

        public Node Expression(int depth)
        {
            Deeper(depth, Peek);
            var left = Term(depth);
            while (IsOp("+") || IsOp("-"))
            {
                char op = Next().Text[0];
                left = new Binary(op, left, Term(depth));
            }
            return left;
        }

        Node Term(int depth)
        {
            var left = Unary(depth);
            while (IsOp("*") || IsOp("/"))
            {
                char op = Next().Text[0];
                left = new Binary(op, left, Unary(depth));
            }
            return left;
        }

        Node Unary(int depth)
        {
            Deeper(depth, Peek);
            if (IsOp("-")) { Next(); return new Negate(Unary(depth + 1)); }
            if (IsOp("+")) { Next(); return Unary(depth + 1); }
            var b = Primary(depth);
            if (IsOp("^")) { Next(); return new Binary('^', b, Unary(depth + 1)); }
            return b;
        }

        Node Primary(int depth)
        {
            var t = Next();
            switch (t.Kind)
            {
                case TokenKind.Number: return new Constant(t.Value);
                case TokenKind.Name:
                    string word = t.Text.ToLowerInvariant();
                    if (IsOp("("))
                    {
                        if (!Functions.TryGetValue(word, out var count)) throw new Problem(FormulaError.UnknownFunction, t);
                        Next();
                        var args = new List<Node>();
                        if (!IsOp(")"))
                            while (true)
                            {
                                args.Add(Expression(depth + 1));
                                if (IsOp(",")) { Next(); continue; }
                                break;
                            }
                        if (!IsOp(")")) throw new Problem(FormulaError.Expected, Peek.Position, ")");
                        Next();
                        if (args.Count < count.Min || args.Count > count.Max) throw new Problem(FormulaError.ArgumentCount, t);
                        return new Call(word, args.ToArray());
                    }
                    if (!known.Contains(word)) throw new Problem(Functions.ContainsKey(word) ? FormulaError.Expected : FormulaError.UnknownName,
                        Functions.ContainsKey(word) ? t.Position + t.Text.Length : t.Position, Functions.ContainsKey(word) ? "(" : t.Text);
                    if (!Uses.Contains(word)) Uses.Add(word);
                    return new Variable(word);
                case TokenKind.Op when t.Text == "(":
                    var inner = Expression(depth + 1);
                    if (!IsOp(")")) throw new Problem(FormulaError.Expected, Peek.Position, ")");
                    Next();
                    return inner;
                default:
                    throw new Problem(FormulaError.Unexpected, t);
            }
        }
    }

    // ── the tree ─────────────────────────────────────────────────────────────────────────────────────────────────

    abstract record Node
    {
        public abstract double Eval(IReadOnlyDictionary<string, double> values);
    }

    sealed record Constant(double Value) : Node
    {
        public override double Eval(IReadOnlyDictionary<string, double> values) => Value;
    }

    sealed record Variable(string Word) : Node
    {
        public override double Eval(IReadOnlyDictionary<string, double> values) => values.TryGetValue(Word, out double v) ? v : double.NaN;
    }

    sealed record Negate(Node Of) : Node
    {
        public override double Eval(IReadOnlyDictionary<string, double> values) => -Of.Eval(values);
    }

    sealed record Binary(char Op, Node Left, Node Right) : Node
    {
        public override double Eval(IReadOnlyDictionary<string, double> values)
        {
            double a = Left.Eval(values), b = Right.Eval(values);
            return Op switch
            {
                '+' => a + b,
                '-' => a - b,
                '*' => a * b,
                '/' => b == 0 ? double.NaN : a / b,
                _ => Math.Pow(a, b),
            };
        }
    }

    sealed record Call(string Function, Node[] Args) : Node
    {
        public override double Eval(IReadOnlyDictionary<string, double> values)
        {
            var a = new double[Args.Length];
            for (int i = 0; i < a.Length; i++) a[i] = Args[i].Eval(values);
            if (a.Any(double.IsNaN)) return double.NaN;
            return Function switch
            {
                "abs" => Math.Abs(a[0]),
                "sqrt" => a[0] < 0 ? double.NaN : Math.Sqrt(a[0]),
                "min" => a.Min(),
                "max" => a.Max(),
                "round" => Round(a[0], a.Length > 1 ? a[1] : 0),
                "floor" => Math.Floor(a[0]),
                "ceil" => Math.Ceiling(a[0]),
                "ln" => a[0] <= 0 ? double.NaN : Math.Log(a[0]),
                "log10" => a[0] <= 0 ? double.NaN : Math.Log10(a[0]),
                "exp" => Math.Exp(a[0]),
                _ => double.NaN,
            };
        }

        static double Round(double v, double digits)
        {
            if (!double.IsFinite(digits) || digits != Math.Floor(digits) || digits < 0 || digits > 15) return double.NaN;
            return Math.Round(v, (int)digits, MidpointRounding.AwayFromZero);
        }
    }
}

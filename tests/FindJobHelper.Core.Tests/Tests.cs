using System.Diagnostics;
using FindJobHelper.Core.Helper;
using FindJobHelper.CVGeneration;

namespace FindJobHelper.Core.Tests;

public sealed class SomeTests
{
    private static readonly RichText text = RichText.Create($"""
    {RichTextFactory.Styled("Hello", StyleFlags.Code | StyleFlags.Italic)} world,
    {RichTextFactory.Href("https://Test.com", RichTextFactory.Bold("url"))}
    Regular text
    """);

    [Fact]
    public void RichTextTest()
    {
        const string expected = """
        Hello world,
        url
        Regular text
        """;
        Assert.Equal(expected: expected, actual: text.ToString());
    }

    [Fact]
    public void RichTextTestTreeEqual()
    {
        var expected = new RichText
        {
            Items = [
                new StyledText
                {
                    Style = StyleFlags.Italic | StyleFlags.Code,
                    Text = "Hello",
                },
                new PlainText
                {
                    Text = " world,\n",
                },
                new Href
                {
                    Text = new StyledText
                    {
                        Style = StyleFlags.Bold,
                        Text = "url",
                    },
                    Url = new("https://Test.com"),
                },
                new PlainText
                {
                    Text = "\nRegular text",
                },
            ],
        };
        var ret = EqualityCheckVisitor.Compare(a: text, b: expected) ?? [];
        Assert.Empty(ret);
    }

    [Fact]
    public Task ToLatex()
    {
        return Verify(text.ToLatexString());
    }

    [Fact]
    public Task ToMarkdown()
    {
        return Verify(text.ToMarkdownString());
    }
}

public static class EqualityCheckVisitor
{
    public static List<string>? Compare(
        RichText a,
        RichText b)
    {
        var data = new VisitationContextData();
        data.Add(StackKey, new()
        {
            Root = b,
        });
        var visitor = VisitationMap.CreateVisitor(data);
        visitor.Visit(a);
        data.TryGet(Errors, out var errors);
        return errors;
    }

    private static void AddError(RichTextVisitor c, string error)
    {
        var errors = c.Data.GetOrAdd(Errors, () => new());
        errors.Add(error);
    }
    private static void ReportChildCountMismatch(
        IRichTextNode node,
        RichTextVisitor c,
        StackFrame frame)
    {
        c.Data.Action = VisitationAction.Stop;
        AddError(c, $"Node '{node}' doesn't have the name number of children as '{frame.Node}'");
    }

    public static readonly RichTextVisitationMap VisitationMap = RichTextVisitorDefaults.CreateBuilder()
        .Each(next => (node, c) =>
        {
            Before();
            if (c.Data.Action != VisitationAction.Recurse)
            {
                return;
            }
            int countBefore = c.Data.Get(StackKey).Count;
            next(node, c);

            if (c.Data.Action != VisitationAction.Recurse)
            {
                return;
            }
            int countAfter = c.Data.Get(StackKey).Count;
            Debug.Assert(countBefore == countAfter, "Popped extra frames?");
            After();

            void ReportChildCountMismatch1(StackFrame frame)
            {
                ReportChildCountMismatch(node, c, frame);
            }

            void Before()
            {
                var stack = c.Data.Get(StackKey);
                IRichTextNode currentNode;
                if (stack.CurrentFrame is { } frame)
                {
                    if (!frame.Children.MoveNext())
                    {
                        ReportChildCountMismatch1(frame);
                        return;
                    }
                    currentNode = frame.Children.Current;
                }
                else
                {
                    currentNode = stack.Root;
                }
                stack.Add(new()
                {
                    Node = currentNode,
                    Children = c.GetChildren(currentNode),
                });
            }
            void After()
            {
                var stack = c.Data.Get(StackKey);
                var frame = stack.CurrentFrame!;
                if (frame.Children.MoveNext())
                {
                    ReportChildCountMismatch1(frame);
                    return;
                }

                stack.Pop();
            }
        })
        .Compare<Href>((a, b) => a.Url.Equals(b.Url))
        .Compare<PlainText>((a, b) => a.Text.Equals(b.Text))
        .Compare<StyledText>(StyledTextsEqual)
        .Default<RichText>()
        .Build();

    private static bool StyledTextsEqual(StyledText left, StyledText right)
    {
        if (!left.Text.Equals(right.Text))
        {
            return false;
        }

        if (!left.Style.Equals(right.Style))
        {
            return false;
        }

        return true;
    }


    extension(RichTextVisitationMapBuilder builder)
    {
        private RichTextVisitationMapBuilder Compare<T>(Func<T, T, bool> compareValue)
            where T : IRichTextNode
        {
            return builder.Override<T>(next => (node, c) =>
            {
                var frame = c.Data.Get(StackKey).CurrentFrame!;
                if (frame.Node is not T currentNode)
                {
                    var currentNodeType = frame.Node.GetType();
                    var message = $"Node types not equal: '{currentNodeType}' and '{typeof(T)}' with values '{frame.Node}' and '{node}'";
                    AddError(c, message);
                }
                else if (!compareValue(arg1: currentNode, arg2: node))
                {
                    AddError(c, $"'{currentNode}' and '{node}' value not equal");
                }

                next(node, c);
            });
        }
    }

    public sealed class StackFrame
    {
        public required IRichTextNode Node;
        public required IEnumerator<IRichTextNode> Children;
    }
    public sealed class Stack : List<StackFrame>
    {
        public required IRichTextNode Root { get; init; }
        public StackFrame? CurrentFrame => Count == 0 ? null : this[Count - 1];
        public IRichTextNode CurrentNode
        {
            get
            {
                if (Count == 0)
                {
                    return Root;
                }
                return CurrentFrame!.Children.Current;
            }
        }

        public void Pop()
        {
            RemoveAt(Count - 1);
        }
    }
    public sealed class ErrorContext : List<string>
    {
    }
    public static readonly Key<ErrorContext> Errors = new(new("Errors"));

    public static readonly Key<Stack> StackKey = new(new("Stack"));
}

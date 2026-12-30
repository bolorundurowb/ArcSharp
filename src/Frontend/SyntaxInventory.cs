using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ArcSharp.Frontend;

// These lists depend only on immutable syntax trees. User trees are collected
// with the request; embedded trees can reuse discovery throughout the process.
sealed class SyntaxInventory
{
    private static readonly ConditionalWeakTable<SyntaxTree, SyntaxInventory> Cache = new();

    public List<TypeDeclarationSyntax> Types { get; } = [];
    public List<DestructorDeclarationSyntax> Destructors { get; } = [];
    public List<MethodDeclarationSyntax> Methods { get; } = [];
    public List<MethodDeclarationSyntax> ExportCandidates { get; } = [];

    public static SyntaxInventory For(SyntaxTree tree) => Cache.GetValue(tree, static tree => new SyntaxInventory(tree));

    private SyntaxInventory(SyntaxTree tree)
    {
        foreach (var node in tree.GetRoot().DescendantNodes())
        {
            switch (node)
            {
                case TypeDeclarationSyntax type:
                    Types.Add(type);
                    break;
                case DestructorDeclarationSyntax destructor:
                    Destructors.Add(destructor);
                    break;
                case MethodDeclarationSyntax method:
                    Methods.Add(method);
                    // A partial method can get attributes from its other declaration.
                    if (method.AttributeLists.Count != 0 || method.Modifiers.Any(SyntaxKind.PartialKeyword))
                    {
                        ExportCandidates.Add(method);
                    }
                    break;
            }
        }
    }
}

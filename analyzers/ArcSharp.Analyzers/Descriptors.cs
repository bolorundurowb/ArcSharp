using ArcSharp.Diagnostics;
using Microsoft.CodeAnalysis;

namespace ArcSharp.Analyzers;

internal static class Descriptors
{
    public static readonly DiagnosticDescriptor UnsupportedConstruct = new(
        id: DiagnosticCatalog.UnsupportedConstructId,
        title: DiagnosticCatalog.UnsupportedConstructTitle,
        messageFormat: "{0}",
        category: DiagnosticCatalog.Category,
        defaultSeverity: (DiagnosticSeverity)DiagnosticCatalog.UnsupportedConstructSeverity,
        isEnabledByDefault: true,
        description: DiagnosticCatalog.UnsupportedConstructDescription);

    public static readonly DiagnosticDescriptor PossibleStrongCycle = new(
        id: DiagnosticCatalog.PossibleStrongCycleId,
        title: DiagnosticCatalog.PossibleStrongCycleTitle,
        messageFormat: "{0}",
        category: DiagnosticCatalog.Category,
        defaultSeverity: (DiagnosticSeverity)DiagnosticCatalog.PossibleStrongCycleSeverity,
        isEnabledByDefault: true,
        description: DiagnosticCatalog.PossibleStrongCycleDescription,
        customTags: new[] { WellKnownDiagnosticTags.CompilationEnd });

    public static readonly DiagnosticDescriptor ArcClrDisagreement = new(
        id: DiagnosticCatalog.ArcClrDisagreementId,
        title: DiagnosticCatalog.ArcClrDisagreementTitle,
        messageFormat: "{0}",
        category: DiagnosticCatalog.Category,
        defaultSeverity: (DiagnosticSeverity)DiagnosticCatalog.ArcClrDisagreementSeverity,
        isEnabledByDefault: true,
        description: DiagnosticCatalog.ArcClrDisagreementDescription);
}

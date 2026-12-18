using HomeDomotic.Domain;

namespace HomeDomotic.Application;

/// <summary>Trouve la condition qui bloque un scénario, avec son chemin dans l’arbre <c>conditions</c>.</summary>
public static class ConditionExplainer
{
    public sealed record Failure(IReadOnlyList<object> Path, AutomationCondition Condition)
    {
        /// <summary>Kind de la feuille fautive, ou <c>any</c> / <c>not</c> pour un groupe.</summary>
        public string Kind => Condition switch
        {
            PredicateCondition p => p.Kind,
            AnyCondition => "any",
            NotCondition => "not",
            _ => "all",
        };
    }

    /// <summary>
    /// <c>null</c> si les conditions sont réunies. Sinon : la première feuille fausse d’un groupe <c>all</c>,
    /// ou le groupe <c>any</c> / <c>not</c> entier quand c’est lui qui échoue (aucune branche vraie / branche vraie).
    /// Même ordre d’évaluation (court-circuit) que le moteur.
    /// </summary>
    public static async Task<Failure?> FirstFailingAsync(AutomationCondition condition, Func<PredicateCondition, Task<bool>> predicate) =>
        await WalkAsync(condition, [], predicate);

    private static async Task<Failure?> WalkAsync(AutomationCondition condition, List<object> path,
        Func<PredicateCondition, Task<bool>> predicate)
    {
        switch (condition)
        {
            case AllCondition all:
                for (var i = 0; i < all.Children.Count; i++)
                {
                    var failure = await WalkAsync(all.Children[i], [.. path, "all", i], predicate);
                    if (failure is not null) return failure;
                }
                return null;
            case AnyCondition any:
                for (var i = 0; i < any.Children.Count; i++)
                    if (await WalkAsync(any.Children[i], [.. path, "any", i], predicate) is null) return null;
                return new Failure(path, any);
            case NotCondition not:
                return await WalkAsync(not.Inner, [.. path, "not"], predicate) is null ? new Failure(path, not) : null;
            case PredicateCondition p:
                return await predicate(p) ? null : new Failure(path, p);
            default:
                throw new InvalidOperationException("Condition inconnue.");
        }
    }
}

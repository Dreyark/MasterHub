using System.Collections.Generic;
using System.Linq;

namespace MasterHub.Core.Actions;

/// <summary>The actions hidden inside another action's parameter, so that checks and warnings see them too.</summary>
public static class NestedActions
{
    /// <summary>The direct ones: the two branches of a conditional action, the actions of the states of a multi-state key.</summary>
    public static IEnumerable<(DeckActionType Action, string Parameter)> Of(DeckActionType action, string? parameter)
    {
        IEnumerable<(DeckActionType Action, string Parameter)> inside = action switch
        {
            DeckActionType.ConditionalAction => Branches(ConditionalActionModel.Parse(parameter)),
            DeckActionType.MultiState => MultiStateModel.Parse(parameter).States.Select(s => (s.Action, s.Parameter)),
            _ => Enumerable.Empty<(DeckActionType, string)>()
        };
        return inside.Where(i => i.Action != DeckActionType.None);
    }

    private static IEnumerable<(DeckActionType, string)> Branches(ConditionalActionModel model) =>
        new[] { (model.IfTrueAction, model.IfTrueParameter ?? ""), (model.IfFalseAction, model.IfFalseParameter ?? "") };
}

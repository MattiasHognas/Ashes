using Ashes.Frontend;

namespace Ashes.Semantics;

// The arena twin of a label inside a body taking several dictionaries of one trait (`both x y =
// (x + x, y + y, tag)`, an Add for `x` and one for `y`) tells them apart by the type variable each
// requirement is over. The label's own lowering had its later parameters' types from the binding's
// type before their bodies were lowered; the twin knew only its first parameter's, so `y + y` was a
// requirement over a fresh variable no dictionary answered, the twin was given up, and no closure
// of the label had an arena copy. The twin's curried parameters are given the types of the label's
// type in the same way (GRC_NO_EVIDENCETWINPARAMETERTYPES).
public sealed partial class Lowering
{
    // Called once the enclosing seeds are saved and cleared; they are restored with that context.
    private void SeedEvidenceTwinParameterTypes(string closureLabel, Expr.Lambda lambda, TypeRef.TFun functionType)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_EVIDENCETWINPARAMETERTYPES") is not null
            || !(IsEvidenceBodyTwinLabel(closureLabel) || IsDictionaryEntryTwinLabel(closureLabel)))
        {
            return;
        }

        _annotationParamTypes = PeelAnnotationParamTypes(functionType, CurriedParameterCount(lambda));
        _annotationParamCursor = 0;
        _annotationTargetLambda = lambda;
    }

    // The parameters of the lambda's curried chain. A dictionary parameter's body destructures its
    // dictionary (a match of one case over lets) around the next lambda.
    private int CurriedParameterCount(Expr.Lambda lambda)
    {
        int count = 0;
        Expr? current = lambda;
        while (current is Expr.Lambda next)
        {
            count++;
            current = next.Body;
            while (_traitDictionaryParameterMetadata.ContainsKey(next.ParamName)
                && current is Expr.Match { Cases.Count: 1 } or Expr.Let)
            {
                current = current is Expr.Match match ? match.Cases[0].Body : ((Expr.Let)current).Body;
            }
        }

        return count;
    }
}

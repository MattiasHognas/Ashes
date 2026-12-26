namespace Ashes.Semantics;

// A binding of a constrained type holds a closure of its evidence: the slot of `let f = levels(3)`
// with `f : a -> (a, Str)` where `a` can be added holds an `evidence -> a -> (a, Str)`, and a
// closure capturing `f` captures that one. Judged by the type the source shows, the admission asked
// about closures no slot of the program holds: a label of the closure's own type, which had no
// complete copy, was no `a -> (a, Str)` and declined nothing, so the capturing closure got a
// copier, and its counted copy kept a closure whose captures stayed in an arena reclaimed behind it.
// The capture is judged by the type of the closure in the slot, each evidence an open type
// (GRC_NO_CAPTUREDEVIDENCECLOSURETYPE).
public sealed partial class Lowering
{
    private TypeRef CapturedClosureType(string name, Binding binding)
    {
        TypeRef type = Prune(binding.Type);
        if (type is not TypeRef.TFun
            || binding is not (Binding.Scheme or Binding.EnvScheme)
            || !RuleSwitches.CAPTUREDEVIDENCECLOSURETYPE
            || !TryGetTraitDictionaryInfo(name, binding, out TraitDictionaryFunctionInfo? info))
        {
            return type;
        }

        for (int index = 0; index < info!.Dictionaries.Count; index++)
        {
            type = new TypeRef.TFun(NewTypeVar(), type);
        }

        return type;
    }

    // The type a closure-environment copy judges a capture by. A constrained value whose definition
    // is a tuple or list literal is lowered as a function of its evidence building the literal at
    // every read, so the slot holds that function however the source type reads: the copy tests and
    // copies it as a closure — a tuple-shaped copy would read the closure cell's fields as elements.
    private TypeRef EvidenceThunkCaptureType(string name, Binding binding)
    {
        TypeRef type = CapturedClosureType(name, binding);
        if (!RuleSwitches.CAPTUREDEVIDENCECLOSURETYPE
            || !EvidenceAggregateThunkEnabled
            || !TryGetTraitDictionaryInfo(name, binding, out TraitDictionaryFunctionInfo? info)
            || Prune(type) is not (TypeRef.TTuple or TypeRef.TList))
        {
            return type;
        }

        for (int index = 0; index < info!.Dictionaries.Count; index++)
        {
            type = new TypeRef.TFun(NewTypeVar(), type);
        }

        return type;
    }
}

namespace Ashes.Semantics;

// A handler post that owns its captures and reads a function a top-level declaration names
// (`r + Ashes.Collection.List.length(a)` after the arm's `resume`, a function of the program's
// own, or a top-level partial application). The declaration's closure lives as long as the
// program and every post is folded before the program ends, so the post's counted copy shares the
// closure's word and owns nothing for it: the capture needs no closure data admission, which a
// still-quantified type cannot get. Without this the post's label lacked the environment-owned
// bit, the owned-posts lowering was given up for the whole program, and the fallback's arena post
// read operation arguments its performer had already released
// (GRC_NO_POSTSHARESTOPLEVELFUNCTION).
public sealed partial class Lowering
{
    // Set while the post closure of a handle whose posts own their captures is lowered.
    private bool _loweringOwnedPostLambda;

    private bool IsTopLevelFunctionSharedByOwnedPost(string name, Binding binding, TypeRef type)
        => RuleSwitches.POSTSHARESTOPLEVELFUNCTION
            && _loweringOwnedPostLambda
            && Prune(type) is TypeRef.TFun
            && binding is not Binding.Self
            && IsTopLevelValueCapture(name, binding);
}

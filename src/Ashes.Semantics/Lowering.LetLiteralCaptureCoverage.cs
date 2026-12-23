namespace Ashes.Semantics;

// What a label's normalizer still depends on is recorded in two parts: the function types to be
// admitted, and the lets of lambda literals its captures are bound to, each copied only once the let
// is found sound. A label capturing nothing but such a let (`let dbl u = y + y in let deep u =
// dbl(u)`) has no type to wait for, and was taken for one that copies every capture whatever is
// admitted. While the let is not yet found sound the label has no normalizer at all: a counted
// closure's copy of `deep` kept its pointer to `dbl` in an arena reclaimed behind it, and read
// whatever was written there next (GRC_NO_LETLITERALCAPTURECOVERAGE).
public sealed partial class Lowering
{
    private static bool LetLiteralCaptureCoverageEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_LETLITERALCAPTURECOVERAGE") is null;

    // Whether every let-bound literal closure the label captures is copied by its normalizer in this
    // lowering.
    private bool CopiesItsLetLiteralCaptures(string closureLabel)
        => !LetLiteralCaptureCoverageEnabled
            || !_closureLabelLetLiteralCaptures.TryGetValue(closureLabel, out List<(LetLiteralKey Definition, TypeRef Type)>? captured)
            || captured.TrueForAll(capture => _soundLetLiterals?.Contains(capture.Definition) == true);
}

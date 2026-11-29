// A program whose only BigInt operation is Ashes.Text.parseBigInt of a computed text still links
// the BigInt runtime the parse calls.
// expect: ok error
let classify text =
    match Ashes.Text.parseBigInt(text) with
        | Ok(_) -> "ok"
        | Error(_) -> "error"

Ashes.IO.print(classify(Ashes.Text.fromInt(1234567) + "890123456789012345") + " " + classify(Ashes.Text.fromInt(12) + "x"))

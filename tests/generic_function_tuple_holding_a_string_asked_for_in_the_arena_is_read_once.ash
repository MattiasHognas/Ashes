// expect: n16|1004893
// A function generic over a numeric trait returns a tuple holding a fresh string; the caller asks for
// an arena result and reads it, once at top level and in a 1,000-iteration loop.
let tagged y = ("n" + Ashes.Text.fromInt(y), y + y)

let shown =
    match tagged(1) with
        | (s, b) -> s + Ashes.Text.fromInt(b + 4)

let recursive loop i acc =
    if i == 0
    then acc
    else
        match tagged(i) with
            | (s, b) -> loop(i - 1)(acc + Ashes.Text.byteLength(s) + b)

Ashes.IO.print(shown + "|" + Ashes.Text.fromInt(loop(1000)(0)))

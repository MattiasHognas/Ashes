// expect: 0-4 2-6 none|<key3>=<value21>|missing closing parenthesis|0-4|300
import Ashes.IO
import Ashes.Text
let build (n: Int) = "key" + Ashes.Text.fromInt(n) + "=value" + Ashes.Text.fromInt(n * 7)

let code = Ashes.Internal.Regex.compileRaw("[a-z]+[0-9]+")

let position found =
    match found with
        | None -> "none"
        | Some((from, to)) -> Ashes.Text.fromInt(from) + "-" + Ashes.Text.fromInt(to)

let find (n: Int) =
    0
    |> Ashes.Internal.Regex.findFrom(code)(build(n))
    |> position

let later (n: Int) =
    0
    |> Ashes.Internal.Regex.findFrom(code)("  " + build(n))
    |> position

let nowhere (n: Int) =
    0
    |> Ashes.Internal.Regex.findFrom(code)("===" + Ashes.Text.fromInt(n))
    |> position

let substituted (n: Int) =
    Ashes.Internal.Regex.substituteAll(code)(build(n))("<" + "$" + Ashes.Text.fromInt(0) + ">")

let failure (n: Int) = Ashes.Internal.Regex.compileError("(open" + Ashes.Text.fromInt(n))

let compiled (n: Int) =
    0
    |> Ashes.Internal.Regex.findFrom(Ashes.Internal.Regex.compileRaw("[a-z]+" + Ashes.Text.fromInt(n)))(build(n))
    |> position

// A named text stays its owner's.
let named (n: Int) =
    (let subject = build(n)
    in
        let found =
            find(n) + position(Ashes.Internal.Regex.findFrom(code)(subject)(0))
        in
            Ashes.Text.byteLength(found) - 6 + Ashes.Text.byteLength(subject) - Ashes.Text.byteLength(build(n)) + 3)

let recursive rounds (n: Int) (sum: Int) =
    if n == 0
    then sum
    else rounds(n - 1)(sum + named(3))

Ashes.IO.print(find(3) + " " + later(3) + " " + nowhere(3) + "|" + substituted(3) + "|" + failure(3) + "|" + compiled(3) + "|" + Ashes.Text.fromInt(rounds(100)(0)))

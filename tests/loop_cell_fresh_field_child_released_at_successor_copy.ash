// expect: t900|t900.2|t900.1|t900.0|
// A loop cell whose field holds a freshly built value (a label concatenated for the round) is
// copied into the successor once the copy carries its own references, and the arena source's
// reference to the child is released with it — the counted copy does not survive one count too
// high per round.

type Box =
    | Box(Str)

let recursive labels (xs: List(Box)) =
    match xs with
        | [] -> ""
        | Box(s) :: rest -> s + "|" + labels(rest)

let recursive tagLoop (i: Int) (n: Int) (st: Str) (acc: List(Box)) =
    if i == n
    then Box(st) :: acc
    else
        tagLoop(i + 1)(n)(st)(Box(let labeled = st + "." + Ashes.Text.fromInt(i)
        in labeled) :: acc)

[]
|> tagLoop(0)(3)("t900")
|> labels
|> Ashes.IO.print

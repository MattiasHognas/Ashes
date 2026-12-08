// expect: 6 10
// A top-level tuple generalized over Add holds a constrained function; reading it as a match scrutinee applies its evidence at the settled type
let double x = x + x

let pair = (double, 1)

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let viaPair =
    match pair with
        | (f, n) -> f(n + 2)

let spent = noise(1000)([])

let again =
    match pair with
        | (f, n) -> f(n + 4)

Ashes.IO.print(Ashes.Text.fromInt(viaPair) + " " + Ashes.Text.fromInt(again))

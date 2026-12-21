// expect: 6 a1a1 1000
// A constrained function whose constrained type occurs only in its result, called before the use that settles it
let double x = x + x

let pairOf u = (double, 1)

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let viaPair =
    match pairOf(Unit) with
        | (f, n) -> f(n + 2)

let viaText k =
    match pairOf(k) with
        | (g, m) -> g("a" + Ashes.Text.fromInt(m))

let spent = noise(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(viaPair) + " " + viaText(Unit) + " " + Ashes.Text.fromInt(spent))

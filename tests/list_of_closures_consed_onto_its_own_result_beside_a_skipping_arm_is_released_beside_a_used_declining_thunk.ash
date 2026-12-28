// expect: used0 k2x7 k1x7 | a2:7 a1:7 | k5x7 5+7 k2x7 2+7 | 9 7 | 0,4,8,3931 | 1000
// A recursive function conses a closure onto its own result in one arm and only calls itself in
// another. The counted result it consed onto was held by an arena cell alone and stayed live.
// The closures capture a list, a string, both in two cells at one step, and nothing; they are kept
// and called after a thousand further allocations, and for zero, one, two and a thousand steps.
// The declining helper, making a closure of the same type, is used: its result is printed first.
let thunk f x =
    given (u: Int) -> f(x) + Ashes.Text.fromInt(u)

let usedThunk =
    thunk(given (s: Str) -> s + "d")("use")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else churn(n - 1)("junk" + Ashes.Text.fromInt(n) :: acc)

let make (n: Int) = ["k" + Ashes.Text.fromInt(n), "x"]

let text (n: Int) = Ashes.Text.fromInt(n)

let recursive lists (n: Int) =
    if n == 0
    then []
    else
        let owned = make(n)
        in
            if n % 3 == 0
            then lists(n - 1)
            else
                (given (u: Int) -> Ashes.Text.join("")(owned) + text(u)) :: lists(n - 1)

let recursive strings (n: Int) =
    match n with
        | 0 -> []
        | 3 -> strings(n - 1)
        | 4 -> strings(n - 2)
        | _ ->
            let owned = "a" + text(n)
            in
                (given (u: Int) -> owned + ":" + text(u)) :: strings(n - 1)

let recursive pairs (n: Int) =
    if n <= 0
    then []
    else
        let owned = make(n)
        in
            if n % 3 == 2
            then
                (given (u: Int) -> Ashes.Text.join("")(owned) + text(u)) :: (given (u: Int) -> text(n) + "+" + text(u)) :: pairs(n - 1)
            else pairs(n - 1)

let recursive plain (n: Int) =
    if n == 0
    then []
    else
        if n == 2
        then plain(n - 1)
        else
            if n == 1
            then
                (given (u: Int) -> text(u)) :: plain(n - 1)
            else
                (given (u: Int) -> text(u + 2)) :: plain(n - 1)

let show (fs: List(Int -> Str)) =
    Ashes.Collection.List.foldLeft(given (s) ->
        given (f) -> s + f(7) + " ")("")(fs)

let recursive size (fs: List(Int -> Str)) (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest ->
            size(rest)(acc + Ashes.Text.byteLength(f(7)))

let many (n: Int) =
    0
    |> size(lists(n))
    |> text

let first = lists(3)

let second = strings(4)

let third = pairs(5)

let fourth = plain(3)

let noise =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(show(first) + "| " + show(second) + "| " + show(third) + "| " + show(fourth) + "| " + many(0) + "," + many(1) + "," + many(2) + "," + many(1000) + " | " + text(noise))

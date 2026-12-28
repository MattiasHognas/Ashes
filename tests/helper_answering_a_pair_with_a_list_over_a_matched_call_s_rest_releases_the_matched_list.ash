// A helper matches a call's result and answers a pair holding a list cell over a part of it:
// `match make(n + 1) with | x :: rest -> (None, "b" :: rest)`, and `match (make(n), make(1)) with
// | (a, b) -> (None, "b" :: b)`. The cell is copied whole into the arena pair, so the pair points at
// nothing of the matched list; the matched list was kept for the pair all the same and never
// released. Each helper is read for 0, 1, 2 and 2,000 calls, after 1,000 further allocations.
// expect: ;|bs1,;|bs2s1,bs1,;|4000 bs2000|;|bs1,;|bs1,bs1,;|4000 bs1|3358
let str (n: Int) = "s" + Ashes.Text.fromInt(n)

let recursive make (n: Int) =
    if n <= 0
    then []
    else str(n) :: make(n - 1)

let recursive names (xs: List(Str)) (acc: Str) =
    match xs with
        | [] -> acc
        | x :: rest -> names(rest)(acc + x)

let recursive noise (i: Int) (acc: List(Str)) =
    if i <= 0
    then Ashes.Collection.List.length(acc)
    else noise(i - 1)(Ashes.Text.fromInt(i) :: acc)

let overRest (n: Int) =
    match make(n + 1) with
        | x :: rest -> (None, "b" :: rest)
        | [] -> (None, "b" :: [])

let overPart (n: Int) =
    match (make(n), make(1)) with
        | (a, b) -> (None, "b" :: b)

let recursive callsRest (n: Int) =
    if n <= 0
    then []
    else overRest(n) :: callsRest(n - 1)

let recursive callsPart (n: Int) =
    if n <= 0
    then []
    else overPart(n) :: callsPart(n - 1)

let recursive shown (rows: List((Maybe(Int), List(Str)))) (acc: Str) =
    match rows with
        | [] -> acc
        | (_, xs) :: rest -> shown(rest)(acc + names(xs)("") + ",")

let first (rows: List((Maybe(Int), List(Str)))) =
    match rows with
        | (_, x :: y :: _) :: _ -> x + y
        | _ -> "-"

let read (rows: List((Maybe(Int), List(Str)))) =
    (let count = noise(1000)([])
    in
        if count == 1000
        then shown(rows)("")
        else "?")

let large (rows: List((Maybe(Int), List(Str)))) =
    (let count = noise(1000)([])
    in Ashes.Text.fromInt(Ashes.Collection.List.length(rows) + count + 1000) + " " + first(rows))

let rowRest =
    read(callsRest(0)) + ";|" + read(callsRest(1)) + ";|" + read(callsRest(2)) + ";|" + large(callsRest(2000))

let rowPart =
    read(callsPart(0)) + ";|" + read(callsPart(1)) + ";|" + read(callsPart(2)) + ";|" + large(callsPart(2000))

let recursive rounds (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        rounds(i - 1)(acc + Ashes.Text.length(i % 7
        |> callsRest
        |> read) + Ashes.Text.length(i % 7
        |> callsPart
        |> read))

Ashes.IO.print(rowRest + "|" + rowPart + "|" + Ashes.Text.fromInt(rounds(100)(0)))

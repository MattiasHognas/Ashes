// expect: 1200
// An element of a list built by recursion holds None and a cell with a literal head over a let's list:
// the cell stays in the arena and still points at the counted list, which the return must keep.
let str (n: Int) = "s" + Ashes.Text.fromInt(n)

let recursive make (n: Int) =
    if n <= 0
    then []
    else str(n) :: make(n - 1)

let mk (t: Str) =
    given (u: Unit) -> t

let recursive names (xs: List(Str)) (acc: Str) =
    match xs with
        | [] -> acc
        | x :: rest -> names(rest)(acc + x)

let show (f: Maybe(Unit -> Str)) =
    match f with
        | Some(g) -> g(Unit)
        | None -> "-"

let recursive built (n: Int) =
    if n <= 0
    then []
    else
        (let ts = make(n)
        in (None, "b" :: ts)) :: built(n - 1)

let recursive run (xs: List((Maybe(Unit -> Str), List(Str)))) (acc: Str) =
    match xs with
        | [] -> acc
        | (f, ts) :: rest -> run(rest)(acc + show(f) + names(ts)(""))

let recursive lp (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        lp(i - 1)(acc + Ashes.Text.length(run(built(i % 5))("")))

0
|> lp(100)
|> Ashes.Text.fromInt
|> Ashes.IO.print

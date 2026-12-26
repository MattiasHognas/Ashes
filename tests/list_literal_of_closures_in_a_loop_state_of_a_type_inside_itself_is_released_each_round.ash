// expect: 9 4 12 104 13 4 1000
// A loop's state is a value of a type inside itself (a Maybe of a Maybe, a constructor with a field of
// its own type), rebuilt each round around a list of closures calls just made: as a literal, as cells
// and as a list of lists. Every closure and the list it reads are released with their round.
type Chain =
    | Link(List(Int -> Int), Maybe(Chain))
    | End

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)("b" + Ashes.Text.fromInt(i) :: acc)

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (x: Int) -> x + Ashes.Collection.List.length(xs))

let recursive literal (n: Int) (m: Maybe(Maybe(List(Int -> Int)))) =
    if n <= 0
    then
        match m with
            | Some(Some(f :: g :: _)) -> f(2) + g(4)
            | _ -> 4
    else literal(n - 1)(Some(Some([mk(n), mk(n + 1)])))

let recursive cells (n: Int) (m: Maybe(Maybe(List(Int -> Int)))) =
    if n <= 0
    then
        match m with
            | Some(Some(f :: g :: _)) -> f(2) + g(7)
            | _ -> 104
    else cells(n - 1)(Some(Some(mk(n) :: [mk(n + 1)])))

let recursive linked (n: Int) (m: Chain) =
    if n <= 0
    then
        match m with
            | Link(f :: _, Some(Link(g :: _, _))) -> f(5) + g(5)
            | _ -> 4
    else
        Some(Link([mk(n + 1)])(None))
        |> Link([mk(n)])
        |> linked(n - 1)

let recursive rounds (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else rounds(i - 1)(acc + literal(i % 4)(None) + cells(i % 3)(None) + linked(i % 5)(End))

let show (n: Int) = Ashes.Text.fromInt(n)

let kept = rounds(100)(0)

Ashes.IO.print(show(literal(3)(None)) + " " + show(literal(0)(None)) + " " + show(cells(3)(None)) + " " + show(cells(0)(None)) + " " + show(linked(4)(End)) + " " + show(linked(0)(End)) + " " + show([]
|> build(1000)
|> Ashes.Collection.List.length))

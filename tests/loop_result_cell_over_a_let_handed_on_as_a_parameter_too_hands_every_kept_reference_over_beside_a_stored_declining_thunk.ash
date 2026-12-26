// expect: used!0,0,0,0,0,0,0,0;0,0,101,1,0,0,0,0;45,45,45,127,0,45,330,45
// Beside a stored declining thunk a loop hands the let it builds on as a parameter and stores it in the
// arena cell that is its next result: the let has a reference for the parameter and one for the cell,
// each kept on a list or a slot beside the loop. The loop's result is the cell, so the caller must
// be given all of them. Covered: the cell written as the argument, behind an if, a match or a let;
// over the let or the parameter before it; holding the earlier cell as well; the parameter's own cell
// returned; no turn, one and ten; the result read at once and kept in a list.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

type H =
    | Cell(List(Int))
    | Both(List(Int), H)
    | Fn(Int -> Int)

let num (n: Int) = Ashes.Text.fromInt(n)

let grow (xs: List(Int)) (i: Int) = i :: xs

let recursive total (xs: List(Int)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + x)

let recursive whole h =
    match h with
        | Cell(js) -> total(js)(0)
        | Both(js, r) -> total(js)(0) * 2 + whole(r)
        | Fn(f) -> f(100)

let recursive direct i n prev view =
    if i == n
    then view
    else
        let more = grow(prev)(i)
        in direct(i + 1)(n)(more)(Cell(more))

let recursive either i n prev view =
    if i == n
    then
        if n % 2 == 0
        then view
        else Cell(prev)
    else
        let more = grow(prev)(i)
        in either(i + 1)(n)(more)(Cell(more))

let mk (n: Int) =
    if n > 5
    then
        n
        |> grow([])
        |> Cell
    else
        Fn(given (k: Int) -> k + n)

let recursive behindIf i n prev view =
    if i == n
    then
        if n % 2 == 0
        then view
        else mk(n)
    else
        let more = grow(prev)(i)
        in
            behindIf(i + 1)(n)(more)(if i % 2 == 1
            then Cell(more)
            else mk(i))

let recursive before i n prev view =
    if i == n
    then view
    else
        let more = grow(prev)(i)
        in before(i + 1)(n)(more)(Cell(prev))

let recursive behindMatch i n prev view =
    if i == n
    then view
    else
        let more = grow(prev)(i)
        in
            behindMatch(i + 1)(n)(more)(match view with
                | Cell(x :: _) ->
                    if x % 3 == 0
                    then view
                    else Cell(more)
                | _ -> Cell(more))

let recursive behindLet i n prev view =
    if i == n
    then view
    else
        let more = grow(prev)(i)
        in
            behindLet(i + 1)(n)(more)(let two = grow(more)(i * 2)
            in
                if i % 2 == 0
                then Cell(two)
                else Cell(more))

let recursive nested i n prev view =
    if i == n
    then
        if n % 2 == 0
        then view
        else Cell(prev)
    else
        let more = grow(prev)(i)
        in
            view
            |> Both(more)
            |> nested(i + 1)(n)(more)

let recursive sometimesNested i n prev view =
    if i == n
    then
        if n % 2 == 0
        then view
        else Cell(prev)
    else
        let more = grow(prev)(i)
        in
            sometimesNested(i + 1)(n)(more)(if i % 2 == 0
            then Both(more)(view)
            else Cell(more))

let recursive sum xs acc =
    match xs with
        | [] -> acc
        | x :: t -> sum(t)(acc + whole(x))

let listed (n: Int) =
    (let a = before(0)(n)([])(Cell([]))
    in
        let b = direct(0)(n + 1)([])(a)
        in sum([a, b, a])(0))

let once (n: Int) =
    num(Cell([])
    |> direct(0)(n)([])
    |> whole) + "," + num(Cell([])
    |> either(0)(n)([])
    |> whole) + "," + num(Cell([])
    |> behindIf(0)(n)([])
    |> whole) + "," + num(listed(n)) + "," + num(Cell([])
    |> behindMatch(0)(n)([])
    |> whole) + "," + num(Cell([])
    |> behindLet(0)(n)([])
    |> whole) + "," + num(Cell([])
    |> nested(0)(n)([])
    |> whole) + "," + num(Cell([])
    |> sometimesNested(0)(n)([])
    |> whole)

Ashes.IO.print(usedThunk(Unit) + once(0) + ";" + once(1) + ";" + once(10))

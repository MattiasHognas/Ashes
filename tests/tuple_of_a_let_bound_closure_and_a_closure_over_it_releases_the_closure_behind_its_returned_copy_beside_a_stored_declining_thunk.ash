// expect: used!0,9,18,1677790;0,9,18,1677790;0,14,28,2566685;0,13,26,2466695;582
// A tuple literal holds a let-bound counted closure beside a closure built over it, the type being
// declined for counted data by the stored thunks, so the tuple is an arena value whose element took
// a reference of its own. The function returns a copy of the tuple and releases the closure behind
// it: with the closure first or second, twice built over, and beside a closure over another one.
// Run 0, 1, 2 and 100,000 times, and kept in a list read after 1,000 further allocations.
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler-filler-filler" :: acc)

let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let single (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "$"
            | [] -> "none"
    in
        given (x: Int) -> Ashes.Text.fromInt(x) + tag)

let wrap (f: Int -> Str) (suffix: Str) =
    given (x: Int) -> f(x) + suffix

let src (n: Int) = ["s" + Ashes.Text.fromInt(n), "t"]

let t1 (n: Int) =
    (let g =
        n
        |> src
        |> single
    in (g, wrap(g)("c")))

let t2 (n: Int) =
    (let g =
        n
        |> src
        |> single
    in (wrap(g)("c"), g))

let t3 (n: Int) =
    (let g =
        n
        |> src
        |> single
    in (g, wrap(g)("a"), wrap(g)("b")))

let t4 (n: Int) =
    (let g =
        n
        |> src
        |> single
    in
        let k =
            n + 1
            |> src
            |> single
        in (g, wrap(k)("c"), k))

let size (which: Int) (n: Int) =
    if which == 1
    then
        match t1(n) with
            | (f, h) -> Ashes.Text.byteLength(f(1) + h(2))
    else
        if which == 2
        then
            match t2(n) with
                | (f, h) -> Ashes.Text.byteLength(f(1) + h(2))
        else
            if which == 3
            then
                match t3(n) with
                    | (f, h, j) -> Ashes.Text.byteLength(f(1) + h(2) + j(3))
            else
                match t4(n) with
                    | (f, h, j) -> Ashes.Text.byteLength(f(1) + h(2) + j(3))

let recursive use (n: Int) (which: Int) (acc: Int) =
    if n == 0
    then acc
    else use(n - 1)(which)(acc + size(which)(n))

let recursive collect (n: Int) (acc: List((Int -> Str, Int -> Str))) =
    if n == 0
    then acc
    else collect(n - 1)(t1(n) :: acc)

let recursive callAll (ps: List((Int -> Str, Int -> Str))) (total: Int) =
    match ps with
        | [] -> total
        | (f, h) :: rest ->
            callAll(rest)(total + Ashes.Text.byteLength(f(1)) + Ashes.Text.byteLength(h(22)))

let stored =
    (let ps = collect(50)([])
    in
        let filler = churn(1000)([])
        in callAll(ps)(0) + filler - 1000)

let row (which: Int) =
    Ashes.Text.fromInt(use(0)(which)(0)) + "," + Ashes.Text.fromInt(use(1)(which)(0)) + "," + Ashes.Text.fromInt(use(2)(which)(0)) + "," + Ashes.Text.fromInt(use(100000)(which)(0))

Ashes.IO.print(usedThunk(0) + row(1) + ";" + row(2) + ";" + row(3) + ";" + row(4) + ";" + Ashes.Text.fromInt(stored))

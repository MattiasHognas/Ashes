// expect: used!0,4,9,838900,584;0,5,9,838895,582;0,4,8,788900,534;0,4,9,855561,598
// An `if` returns a let-bound counted closure on one branch and the closure a call returns on the
// other, the type being declined for counted data by the stored thunks. The lists both closures
// were built from are released on either branch: with the call over the other closure first or
// second, in a three-way choice with a call over the returned closure itself, and beside a call
// that names neither. Run 0, 1, 2 and 100,000 times, and kept in a list read after 1,000 further
// allocations.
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

let b1 (n: Int) =
    (let g =
        n
        |> src
        |> single
    in
        let k =
            n + 1
            |> src
            |> single
        in
            if n % 2 == 0
            then wrap(g)("w")
            else k)

let b2 (n: Int) =
    (let g =
        n
        |> src
        |> single
    in
        let k =
            n + 1
            |> src
            |> single
        in
            if n % 2 == 0
            then k
            else wrap(g)("w"))

let b3 (n: Int) =
    (let k =
        n + 1
        |> src
        |> single
    in
        if n % 3 == 0
        then
            n + 2
            |> src
            |> single
        else k)

let b4 (n: Int) =
    (let g =
        n
        |> src
        |> single
    in
        let k =
            n + 1
            |> src
            |> single
        in
            if n % 3 == 0
            then wrap(g)("a")
            else
                if n % 3 == 1
                then k
                else wrap(k)("b"))

let pickOf (which: Int) (n: Int) =
    if which == 1
    then b1(n)
    else
        if which == 2
        then b2(n)
        else
            if which == 3
            then b3(n)
            else b4(n)

let recursive use (n: Int) (which: Int) (acc: Int) =
    if n == 0
    then acc
    else
        use(n - 1)(which)(acc + Ashes.Text.byteLength(pickOf(which)(n)(7)))

let recursive collect (n: Int) (which: Int) (acc: List(Int -> Str)) =
    if n == 0
    then acc
    else collect(n - 1)(which)(pickOf(which)(n) :: acc)

let recursive callAll (fs: List(Int -> Str)) (total: Int) =
    match fs with
        | [] -> total
        | f :: rest ->
            callAll(rest)(total + Ashes.Text.byteLength(f(1)) + Ashes.Text.byteLength(f(22)))

let stored (which: Int) =
    (let fs = collect(50)(which)([])
    in
        let filler = churn(1000)([])
        in callAll(fs)(0) + filler - 1000)

let row (which: Int) =
    Ashes.Text.fromInt(use(0)(which)(0)) + "," + Ashes.Text.fromInt(use(1)(which)(0)) + "," + Ashes.Text.fromInt(use(2)(which)(0)) + "," + Ashes.Text.fromInt(use(100000)(which)(0)) + "," + Ashes.Text.fromInt(stored(which))

Ashes.IO.print(usedThunk(0) + row(1) + ";" + row(2) + ";" + row(3) + ";" + row(4))

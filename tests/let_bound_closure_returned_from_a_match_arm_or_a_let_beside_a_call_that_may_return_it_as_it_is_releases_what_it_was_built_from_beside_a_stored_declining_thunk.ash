// expect: used!0,4,8,788900,534;0,4,8,788900,534;0,4,8,838900,582;0,4,8,813900,558;0,4,8,788900,534;0,4,8,838900,582;0,4,8,813900,558;0,4,8,788900,534
// A match returns a let-bound counted closure in one arm and, in the other, the result of a call
// that is given that closure and may return it as it is, the type being declined for counted data
// by the stored thunks: the call returns it always, in either arm order, returns it or another
// let-bound closure, or returns it or a closure wrapping it. The same three calls let-bound in an
// `if` branch, and the first behind an unrelated `let`. The function holds the closure in more
// than one owned slot then; one reference goes to the caller, the rest and what the closures were
// built from are released. Run 0, 1, 2 and 100,000 times, and kept in a list read after 1,000
// further allocations.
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

let same (f: Int -> Str) = f

let either (f: Int -> Str) (h: Int -> Str) (n: Int) =
    if n % 4 == 0
    then f
    else h

let maybe (f: Int -> Str) (n: Int) =
    if n % 4 == 0
    then wrap(f)("m")
    else f

let src (n: Int) = ["s" + Ashes.Text.fromInt(n), "t"]

let m1 (n: Int) =
    (let k =
        n + 1
        |> src
        |> single
    in
        match n % 2 with
            | 0 -> same(k)
            | _ -> k)

let m2 (n: Int) =
    (let k =
        n + 1
        |> src
        |> single
    in
        match n % 2 with
            | 0 -> k
            | _ -> same(k))

let m3 (n: Int) =
    (let g =
        n * 100
        |> src
        |> single
    in
        let k =
            n + 1
            |> src
            |> single
        in
            match n % 2 with
                | 0 -> either(g)(k)(n)
                | _ -> k)

let m4 (n: Int) =
    (let k =
        n + 1
        |> src
        |> single
    in
        match n % 2 with
            | 0 -> maybe(k)(n)
            | _ -> k)

let l1 (n: Int) =
    (let k =
        n + 1
        |> src
        |> single
    in
        if n % 2 == 0
        then
            let j = same(k)
            in j
        else k)

let l3 (n: Int) =
    (let g =
        n * 100
        |> src
        |> single
    in
        let k =
            n + 1
            |> src
            |> single
        in
            if n % 2 == 0
            then
                let j = either(g)(k)(n)
                in j
            else k)

let l4 (n: Int) =
    (let k =
        n + 1
        |> src
        |> single
    in
        if n % 2 == 0
        then
            let j = maybe(k)(n)
            in j
        else k)

let behind (n: Int) =
    (let k =
        n + 1
        |> src
        |> single
    in
        if n % 2 == 0
        then
            let m = n + 1
            in same(k)
        else k)

let pickOf (which: Int) (n: Int) =
    match which with
        | 1 -> m1(n)
        | 2 -> m2(n)
        | 3 -> m3(n)
        | 4 -> m4(n)
        | 5 -> l1(n)
        | 6 -> l3(n)
        | 7 -> l4(n)
        | _ -> behind(n)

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

Ashes.IO.print(usedThunk(0) + row(1) + ";" + row(2) + ";" + row(3) + ";" + row(4) + ";" + row(5) + ";" + row(6) + ";" + row(7) + ";" + row(8))

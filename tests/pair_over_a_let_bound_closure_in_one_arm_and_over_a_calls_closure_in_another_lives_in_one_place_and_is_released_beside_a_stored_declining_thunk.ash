// expect: used!0,4,8,788900,534;0,4,8,788900,534;0,4,8,822233,566;0,4,8,788900,534;0,4,8,788900,534;0,4,8,788900,534;0,4,8,788900,534
// The arms of an `if` or `match` are pair literals: one holds a let-bound counted closure, another
// the closure a call returns, the type being declined for counted data by the stored thunks. The
// arms in either order, three arms (a wrapping call, the closure, a call returning it), a triple, a
// record, a pair whose other field is a list both arms share, and the pair taken apart in the same
// function. Both pairs live in one place, and the closure, the pair and what they were built from
// are released on every path. Run 0, 1, 2 and 100,000 times, and kept in a list read after 1,000
// further allocations.
type Held =
    | run: Int -> Str
    | mark: Int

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

let pairOut (n: Int) =
    (let k =
        n + 1
        |> src
        |> single
    in
        if n % 2 == 0
        then (same(k), 1)
        else (k, 2))

let pairFlipped (n: Int) =
    (let k =
        n + 1
        |> src
        |> single
    in
        if n % 2 == 0
        then (k, 2)
        else (same(k), 1))

let threeArms (n: Int) =
    (let k =
        n + 1
        |> src
        |> single
    in
        match n % 3 with
            | 0 -> (wrap(k)("w"), 1)
            | 1 -> (k, 2)
            | _ -> (same(k), 3))

let tripleOut (n: Int) =
    (let k =
        n + 1
        |> src
        |> single
    in
        if n % 2 == 0
        then (same(k), 1, "a")
        else (k, 2, "b"))

let recordOut (n: Int) =
    (let k =
        n + 1
        |> src
        |> single
    in
        if n % 2 == 0
        then Held(run = same(k), mark = 1)
        else Held(run = k, mark = 2))

let sharedList (n: Int) =
    (let xs = src(n)
    in
        let k =
            n + 1
            |> src
            |> single
        in
            if n % 2 == 0
            then (same(k), xs)
            else (k, xs))

let takenApart (n: Int) =
    (let k =
        n + 1
        |> src
        |> single
    in
        match if n % 2 == 0
        then (same(k), 1)
        else (k, 2) with
            | (f, _) -> f)

let pickOf (which: Int) (n: Int) =
    match which with
        | 1 ->
            match pairOut(n) with
                | (f, _) -> f
        | 2 ->
            match pairFlipped(n) with
                | (f, _) -> f
        | 3 ->
            match threeArms(n) with
                | (f, _) -> f
        | 4 ->
            match tripleOut(n) with
                | (f, _, _) -> f
        | 5 ->
            let held = recordOut(n)
            in held.run
        | 6 ->
            match sharedList(n) with
                | (f, _) -> f
        | _ -> takenApart(n)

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

Ashes.IO.print(usedThunk(0) + row(1) + ";" + row(2) + ";" + row(3) + ";" + row(4) + ";" + row(5) + ";" + row(6) + ";" + row(7))

// expect: used!0,4,8,788900,534;0,4,9,838900,584;0,4,8,788900,534;0,4,9,813900,560;0,4,8,788900,534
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

let mkPair (f: Int -> Str) = (wrap(f)("w"), 1)

let passPair (f: Int -> Str) = (f, 1)

let doubled x (f: Int -> Str) = (f, x + x)

let throughParameter (mk: (Int -> Str) -> (Int -> Str, Int)) (n: Int) =
    (let k =
        n + 1
        |> src
        |> single
    in
        match n % 2 with
            | 0 -> mk(k)
            | _ -> (k, 2))

let rowPass (n: Int) = throughParameter(passPair)(n)

let rowMake (n: Int) = throughParameter(mkPair)(n)

let rowConstrained (n: Int) =
    (let k =
        n + 1
        |> src
        |> single
    in
        match n % 2 with
            | 0 -> doubled(n)(k)
            | _ -> (k, 2))

let rowNestedArena (n: Int) =
    (let k =
        n + 1
        |> src
        |> single
    in
        match n % 2 with
            | 0 ->
                if n % 4 == 0
                then (same(k), 1)
                else (wrap(k)("w"), 3)
            | _ -> (k, 2))

let rowNestedNamed (n: Int) =
    (let k =
        n + 1
        |> src
        |> single
    in
        match n % 2 with
            | 0 -> (same(k), 1)
            | _ ->
                match n % 3 with
                    | 0 -> (k, 2)
                    | _ -> (k, 3))

let pairOf (which: Int) (n: Int) =
    match which with
        | 1 -> rowPass(n)
        | 2 -> rowMake(n)
        | 3 -> rowConstrained(n)
        | 4 -> rowNestedArena(n)
        | _ -> rowNestedNamed(n)

let recursive run (which: Int) (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        match pairOf(which)(n) with
            | (f, _) ->
                run(which)(n - 1)(acc + Ashes.Text.byteLength(f(7)))

let closureOf (which: Int) (n: Int) =
    match pairOf(which)(n) with
        | (f, _) -> f

let recursive collect (n: Int) (which: Int) (acc: List(Int -> Str)) =
    if n == 0
    then acc
    else collect(n - 1)(which)(closureOf(which)(n) :: acc)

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
    Ashes.Text.fromInt(run(which)(0)(0)) + "," + Ashes.Text.fromInt(run(which)(1)(0)) + "," + Ashes.Text.fromInt(run(which)(2)(0)) + "," + Ashes.Text.fromInt(run(which)(100000)(0)) + "," + Ashes.Text.fromInt(stored(which))

Ashes.IO.print(usedThunk(0) + row(1) + ";" + row(2) + ";" + row(3) + ";" + row(4) + ";" + row(5))

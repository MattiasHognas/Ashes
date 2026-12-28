// expect: used!0,4,8,788900;0,8,17,5000750000;0,2,4,588895;0,4,8,788900;0,4,9,838900;0,4,8,788900;534,534,534,584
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

let idOf v = v

let gen (c: Bool) make keep (n: Int) =
    (let k = make(n)
    in
        if c
        then (keep(k), 1)
        else (k, 2))

let closureOf (n: Int) =
    n + 1
    |> src
    |> single

let adder (n: Int) =
    given (x: Int) -> x + n

let label (n: Int) = "s" + Ashes.Text.fromInt(n)

let behindLet (n: Int) =
    (let k =
        n + 1
        |> src
        |> single
    in
        if n % 2 == 0
        then (same(k), 1)
        else
            let m = n + 1
            in (k, m))

let mkPair (f: Int -> Str) = (wrap(f)("w"), 1)

let besideCall (n: Int) =
    (let k =
        n + 1
        |> src
        |> single
    in
        match n % 2 with
            | 0 -> mkPair(k)
            | _ -> (k, 2))

let recursive useS (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        match gen(n % 2 == 0)(closureOf)(idOf)(n) with
            | (f, _) ->
                useS(n - 1)(acc + Ashes.Text.byteLength(f(7)))

let recursive useI (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        match gen(n % 2 == 0)(adder)(idOf)(n) with
            | (f, _) -> useI(n - 1)(acc + f(7))

let recursive useT (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        match gen(n % 2 == 0)(label)(idOf)(n) with
            | (s, _) -> useT(n - 1)(acc + Ashes.Text.byteLength(s))

let recursive useB (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        match behindLet(n) with
            | (f, _) ->
                useB(n - 1)(acc + Ashes.Text.byteLength(f(7)))

let passPair (f: Int -> Str) = (f, 1)

let besideReturnedArgument (n: Int) =
    (let k =
        n + 1
        |> src
        |> single
    in
        match n % 2 with
            | 0 -> passPair(k)
            | _ -> (k, 2))

let recursive useP (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        match besideReturnedArgument(n) with
            | (f, _) ->
                useP(n - 1)(acc + Ashes.Text.byteLength(f(7)))

let recursive useC (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        match besideCall(n) with
            | (f, _) ->
                useC(n - 1)(acc + Ashes.Text.byteLength(f(7)))

let pickOf (which: Int) (n: Int) =
    match which with
        | 1 ->
            match gen(n % 2 == 0)(closureOf)(idOf)(n) with
                | (f, _) -> f
        | 2 ->
            match behindLet(n) with
                | (f, _) -> f
        | 3 ->
            match besideCall(n) with
                | (f, _) -> f
        | _ ->
            match besideReturnedArgument(n) with
                | (f, _) -> f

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

let row (use: Int -> Int -> Int) =
    Ashes.Text.fromInt(use(0)(0)) + "," + Ashes.Text.fromInt(use(1)(0)) + "," + Ashes.Text.fromInt(use(2)(0)) + "," + Ashes.Text.fromInt(use(100000)(0))

Ashes.IO.print(usedThunk(0) + row(useS) + ";" + row(useI) + ";" + row(useT) + ";" + row(useB) + ";" + row(useC) + ";" + row(useP) + ";" + Ashes.Text.fromInt(stored(4)) + "," + Ashes.Text.fromInt(stored(1)) + "," + Ashes.Text.fromInt(stored(2)) + "," + Ashes.Text.fromInt(stored(3)))

// expect: used!0,7,14,1477790,914;0,6,12,988895,732;0,6,12,988895,732;0,6,12,988895,732;0,6,12,1377790,814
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

let pair (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "#"
            | [] -> "none"
    in
        let mk (k: Int) (y: Int) =
            let own = Ashes.Text.fromInt(k + y) + "p"
            in
                given (x) -> Ashes.Text.fromInt(x + k + y) + tag + own
        in mk(1))

let single (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "$"
            | [] -> "none"
    in
        given (x: Int) -> Ashes.Text.fromInt(x) + tag)

let wrap (f: Int -> Str) (suffix: Str) =
    given (x: Int) -> f(x) + suffix

let recursive callAll (fs: List(Int -> Str)) (total: Int) =
    match fs with
        | [] -> total
        | f :: rest ->
            callAll(rest)(total + Ashes.Text.length(f(1)) + Ashes.Text.length(f(22)))

let recursive firstOf (fs: List(Int -> Str)) =
    match fs with
        | [] -> "none"
        | f :: [] -> f(7)
        | _ :: rest -> firstOf(rest)

let headOf (xs: List(Str)) =
    match xs with
        | h :: _ -> h
        | [] -> "none"

let wrap3 (f: Int -> Str) (names: List(Str)) (suffix: Str) =
    given (x: Int) -> f(x) + headOf(names) + suffix

let wrap2 (f: Int -> Str) (names: List(Str)) =
    given (x: Int) -> f(x) + headOf(names)

let overItsOwnList (n: Int) =
    (let src = ["n" + Ashes.Text.fromInt(n), "t"]
    in
        let g = single(src)
        in wrap3(g)(src)("3"))

let overAnotherList (n: Int) =
    (let src = ["n" + Ashes.Text.fromInt(n), "t"]
    in
        let g = single(["q"])
        in wrap3(g)(src)("3"))

let overAnUnnamedList (n: Int) =
    (let g = single(["q"])
    in wrap3(g)(["n" + Ashes.Text.fromInt(n), "t"])("3"))

let overAnUnnamedClosure (n: Int) =
    (let src = ["n" + Ashes.Text.fromInt(n), "t"]
    in
        wrap3(single(["q"]))(src)("3"))

let withoutSuffix (n: Int) =
    (let src = ["n" + Ashes.Text.fromInt(n), "t"]
    in
        let g = single(src)
        in wrap2(g)(src))

let make (which: Int) (n: Int) =
    match which with
        | 1 -> overItsOwnList(n)
        | 2 -> overAnotherList(n)
        | 3 -> overAnUnnamedList(n)
        | 4 -> overAnUnnamedClosure(n)
        | _ -> withoutSuffix(n)

let recursive run (which: Int) (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        run(which)(n - 1)(acc + Ashes.Text.byteLength(make(which)(n)(7)))

let recursive collect (n: Int) (which: Int) (acc: List(Int -> Str)) =
    if n == 0
    then acc
    else collect(n - 1)(which)(make(which)(n) :: acc)

let stored (which: Int) =
    (let fs = collect(50)(which)([])
    in
        let count = churn(1000)([])
        in callAll(fs)(count - 1000))

let row (which: Int) =
    Ashes.Text.fromInt(run(which)(0)(0)) + "," + Ashes.Text.fromInt(run(which)(1)(0)) + "," + Ashes.Text.fromInt(run(which)(2)(0)) + "," + Ashes.Text.fromInt(run(which)(100000)(0)) + "," + Ashes.Text.fromInt(stored(which))

Ashes.IO.print(usedThunk(0) + row(1) + ";" + row(2) + ";" + row(3) + ";" + row(4) + ";" + row(5))

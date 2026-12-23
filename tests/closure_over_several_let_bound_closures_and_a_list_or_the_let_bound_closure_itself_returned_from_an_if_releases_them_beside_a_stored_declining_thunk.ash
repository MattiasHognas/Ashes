// expect: used!0,9,18,1677790,1164;0,12,24,1977790,1514;0,10,20,2166685,1346;0,7,11,1133340,722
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

let wrap4 (f: Int -> Str) (h: Int -> Str) (names: List(Str)) =
    given (x: Int) -> f(x) + h(x) + headOf(names)

let wrap5 (f: Int -> Str) (h: Int -> Str) (j: Int -> Str) (names: List(Str)) =
    given (x: Int) -> f(x) + h(x) + j(x) + headOf(names)

let overTwo (n: Int) =
    (let src = ["n" + Ashes.Text.fromInt(n), "t"]
    in
        let g = single(src)
        in
            let k = single(["k"])
            in wrap4(g)(k)(src))

let overThree (n: Int) =
    (let src = ["n" + Ashes.Text.fromInt(n), "t"]
    in
        let g = single(src)
        in
            let k = single(["k"])
            in
                let j = single(["j"])
                in wrap5(g)(k)(j)(src))

let overOneTwice (n: Int) =
    (let src = ["n" + Ashes.Text.fromInt(n), "t"]
    in
        let g = single(src)
        in wrap4(g)(g)(src))

let itselfOrWrapped (n: Int) =
    (let src = ["n" + Ashes.Text.fromInt(n), "t"]
    in
        let g = single(src)
        in
            if n % 2 == 0
            then g
            else wrap3(g)(src)("3"))

let make (which: Int) (n: Int) =
    match which with
        | 1 -> overTwo(n)
        | 2 -> overThree(n)
        | 3 -> overOneTwice(n)
        | _ -> itselfOrWrapped(n)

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

Ashes.IO.print(usedThunk(0) + row(1) + ";" + row(2) + ";" + row(3) + ";" + row(4))

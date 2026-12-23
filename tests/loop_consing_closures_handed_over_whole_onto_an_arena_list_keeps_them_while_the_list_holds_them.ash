// expect: used!4a11#3p1b12$w1c13$c4d14#3p5d15#4p1e16$x1f17$1e17$;0none,667f1$7e1$,1257e2$x,105278407e100000$x
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler-filler-filler" :: acc)

let thunk f x =
    given (_u) -> f(x)

// The thunk's closures are kept in a list that is read later: its label is held by data, so it
// declines every function type it may be, and a list of such closures is an arena list.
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

let applied (n: Int) =
    (let src = ["a" + Ashes.Text.fromInt(n), "t"]
    in
        let g = pair(src)
        in g(2))

let wrapped (n: Int) =
    (let src = ["b" + Ashes.Text.fromInt(n), "t"]
    in
        let g = single(src)
        in wrap(g)("w"))

let captured (n: Int) =
    (let src = ["c" + Ashes.Text.fromInt(n), "t"]
    in
        let g = single(src)
        in
            given (x: Int) -> g(x) + "c")

let joined (n: Int) =
    (let src = ["d" + Ashes.Text.fromInt(n), "t"]
    in
        let g = pair(src)
        in
            let h = g(2)
            in
                if n % 2 == 0
                then h
                else g(3))

let twoOwners (n: Int) =
    (let g = single(["e" + Ashes.Text.fromInt(n)])
    in
        let h = single(["f" + Ashes.Text.fromInt(n)])
        in
            if n % 2 == 0
            then wrap(g)("x")
            else
                given (x: Int) -> h(x) + g(x))

let recursive collect (n: Int) (acc: List(Int -> Str)) =
    if n == 0
    then acc
    else collect(n - 1)(applied(n) :: wrapped(n) :: captured(n) :: joined(n) :: twoOwners(n) :: acc)

let kept (n: Int) =
    (let fs = collect(n)([])
    in
        let count = churn(1000)([])
        in
            Ashes.Text.fromInt(callAll(fs)(count - 1000)) + firstOf(fs))

Ashes.IO.print(usedThunk(0) + applied(11)(1) + wrapped(12)(1) + captured(13)(1) + joined(14)(1) + joined(15)(1) + twoOwners(16)(1) + twoOwners(17)(1) + ";" + kept(0) + "," + kept(1) + "," + kept(2) + "," + kept(100000))

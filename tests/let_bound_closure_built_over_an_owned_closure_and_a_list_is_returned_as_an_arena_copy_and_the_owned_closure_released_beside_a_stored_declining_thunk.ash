// expect: used!0,5,10,500000;0,4,9,460000;0none,112s1$w,222s1$w,18777902s1$w;0none,92s2$,202s2$,17778002s2$;1000
// A function owning a list and a counted closure over it, binding the closure a call built over
// that closure to a name and returning the name (`let g = single(src(n)) in let h = wrap(g)("w")
// in h`), or picking between it and another owned closure, beside thunks kept in a list. The
// result's arena copy was made for the list and holds a copy of the closure too, yet the owned
// closure was never released. Applied at once in loops of 0, 1, 2 and 100,000 rounds, and kept in
// a list over as many rounds and read after further allocations.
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

let src (n: Int) = ["s" + Ashes.Text.fromInt(n), "t"]

let single (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "$"
            | [] -> "none"
    in
        given (x: Int) -> Ashes.Text.fromInt(x) + tag)

let wrap (f: Int -> Str) (suffix: Str) =
    given (x: Int) -> f(x) + suffix

let named (n: Int) =
    (let g =
        n
        |> src
        |> single
    in
        let h = wrap(g)("w")
        in h)

let picked (n: Int) =
    (let g =
        n
        |> src
        |> single
    in
        let h = wrap(g)("w")
        in
            let k =
                n + 1
                |> src
                |> single
            in
                if n % 2 == 0
                then h
                else k)

let recursive use (make: Int -> Int -> Str) (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        use(make)(n - 1)(acc + Ashes.Text.byteLength(make(n % 10)(1)))

let recursive collect (make: Int -> Int -> Str) (n: Int) (acc: List(Int -> Str)) =
    if n == 0
    then acc
    else collect(make)(n - 1)(make(n) :: acc)

let recursive callAll (fs: List(Int -> Str)) (total: Int) =
    match fs with
        | [] -> total
        | f :: rest ->
            callAll(rest)(total + Ashes.Text.byteLength(f(1)) + Ashes.Text.byteLength(f(22)))

let lastOf (fs: List(Int -> Str)) =
    match fs with
        | [] -> "none"
        | f :: _ -> f(2)

let kept (make: Int -> Int -> Str) (n: Int) =
    (let fs = collect(make)(n)([])
    in
        let count = churn(1000)([])
        in
            Ashes.Text.fromInt(callAll(fs)(count - 1000)) + lastOf(fs))

let uses (make: Int -> Int -> Str) =
    Ashes.Text.fromInt(use(make)(0)(0)) + "," + Ashes.Text.fromInt(use(make)(1)(0)) + "," + Ashes.Text.fromInt(use(make)(2)(0)) + "," + Ashes.Text.fromInt(use(make)(100000)(0))

let keeps (make: Int -> Int -> Str) = kept(make)(0) + "," + kept(make)(1) + "," + kept(make)(2) + "," + kept(make)(100000)

Ashes.IO.print(usedThunk(0) + uses(named) + ";" + uses(picked) + ";" + keeps(named) + ";" + keeps(picked) + ";" + Ashes.Text.fromInt(churn(1000)([])))

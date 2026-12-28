// expect: used!0,5,10,500000;0none,112a1$w,222a1$w,18777902a1$w;1000
// A function owning a counted closure and returning the closure a call built over it
// (`let g = single(src) in wrap(g)("w")`), beside thunks kept in a list, which make the closure
// type one counted data declines: the returned closure had no counted copy, so the function could
// hand nothing over and its owned closure was never released. Applied at once in loops of 0, 1, 2
// and 100,000 rounds, and kept in a list over as many rounds and read after further allocations.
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

let single (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "$"
            | [] -> "none"
    in
        given (x: Int) -> Ashes.Text.fromInt(x) + tag)

let wrap (f: Int -> Str) (suffix: Str) =
    given (x: Int) -> f(x) + suffix

let wrapped (n: Int) =
    (let src = ["a" + Ashes.Text.fromInt(n), "t"]
    in
        let g = single(src)
        in wrap(g)("w"))

let recursive use (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        use(n - 1)(acc + Ashes.Text.byteLength(wrapped(7)(1)))

let recursive collect (n: Int) (acc: List(Int -> Str)) =
    if n == 0
    then acc
    else collect(n - 1)(wrapped(n) :: acc)

let recursive callAll (fs: List(Int -> Str)) (total: Int) =
    match fs with
        | [] -> total
        | f :: rest ->
            callAll(rest)(total + Ashes.Text.byteLength(f(1)) + Ashes.Text.byteLength(f(22)))

let lastOf (fs: List(Int -> Str)) =
    match fs with
        | [] -> "none"
        | f :: _ -> f(2)

let kept (n: Int) =
    (let fs = collect(n)([])
    in
        let count = churn(1000)([])
        in
            Ashes.Text.fromInt(callAll(fs)(count - 1000)) + lastOf(fs))

Ashes.IO.print(usedThunk(0) + Ashes.Text.fromInt(use(0)(0)) + "," + Ashes.Text.fromInt(use(1)(0)) + "," + Ashes.Text.fromInt(use(2)(0)) + "," + Ashes.Text.fromInt(use(100000)(0)) + ";" + kept(0) + "," + kept(1) + "," + kept(2) + "," + kept(100000) + ";" + Ashes.Text.fromInt(churn(1000)([])))

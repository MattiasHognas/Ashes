// expect: used!1e1$c,1e2$x,1b3$w+;0,11,22,1100000;0none,241b1$w+,481b2$w+,39555801b100000$w+;1000
// A function owning a counted closure that returns, on one arm, a closure literal over it
// (`if c then wrap(g)("x") else given (x) -> g(x) + "c"`), or the closure a call built over the
// closure another call built over it (`wrap(wrap(g)("w"))("+")`), beside thunks kept in a list,
// which make the closure type one an arena closure is built for. The returned closure captures an
// arena copy of the owned closure; its counted copy declined because of that capture, so no
// caller was handed the result and the owned closure was never released. The closures are
// applied at once in a loop, and consed onto a list that is read after 1,000 further
// allocations, for 0, 1, 2 and 100,000 rounds.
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

let either (n: Int) =
    (let g = single(["e" + Ashes.Text.fromInt(n)])
    in
        if n % 2 == 0
        then wrap(g)("x")
        else
            given (x: Int) -> g(x) + "c")

let wrappedTwice (n: Int) =
    (let g = single(["b" + Ashes.Text.fromInt(n)])
    in
        wrap(wrap(g)("w"))("+"))

let recursive use (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        use(n - 1)(acc + Ashes.Text.byteLength(either(n % 2)(1)) + Ashes.Text.byteLength(wrappedTwice(7)(1)))

let recursive collect (n: Int) (acc: List(Int -> Str)) =
    if n == 0
    then acc
    else collect(n - 1)(either(n) :: wrappedTwice(n) :: acc)

let recursive callAll (fs: List(Int -> Str)) (total: Int) =
    match fs with
        | [] -> total
        | f :: rest ->
            callAll(rest)(total + Ashes.Text.byteLength(f(1)) + Ashes.Text.byteLength(f(22)))

let recursive lastOf (fs: List(Int -> Str)) =
    match fs with
        | [] -> "none"
        | f :: [] -> f(1)
        | _ :: rest -> lastOf(rest)

let kept (n: Int) =
    (let fs = collect(n)([])
    in
        let count = churn(1000)([])
        in
            Ashes.Text.fromInt(callAll(fs)(count - 1000)) + lastOf(fs))

Ashes.IO.print(usedThunk(0) + either(1)(1) + "," + either(2)(1) + "," + wrappedTwice(3)(1) + ";" + Ashes.Text.fromInt(use(0)(0)) + "," + Ashes.Text.fromInt(use(1)(0)) + "," + Ashes.Text.fromInt(use(2)(0)) + "," + Ashes.Text.fromInt(use(100000)(0)) + ";" + kept(0) + "," + kept(1) + "," + kept(2) + "," + kept(100000) + ";" + Ashes.Text.fromInt(churn(1000)([])))

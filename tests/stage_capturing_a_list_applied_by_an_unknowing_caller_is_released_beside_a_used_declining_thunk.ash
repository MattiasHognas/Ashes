// expect: used! 1000 1000 c1 c1 1002 1003 1000 0 1000 1000000 c1 2000 1000
// A generic function applying a closure to two arguments (`use g = g(counts)(0)`) whose stage
// captures a list: the function's result may point into the stage, so only its caller, once it
// holds the result, can release it. The stage, its environment and the whole list it retained
// stayed live. Results that are an integer and a string of the captured list itself; the
// arguments in the other order; a wrapper returning the string; 0, 1 and 1,000 calls; read after
// 1,000 further allocations.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let num (n: Int) = Ashes.Text.fromInt(n)

let junk = churn(1000)([])

let recursive joined (xs: List(Int -> Int)) (acc: Int) =
    match xs with
        | [] -> acc
        | f :: rest -> joined(rest)(acc + f(Ashes.Collection.List.length(junk) - 1000))

let counts =
    [given (n) -> n + 400, given (n) -> n + 600]

let recursive headOf (xs: List(Str)) (fallback: Str) =
    match xs with
        | [] -> fallback
        | x :: _ ->
            if Ashes.Collection.List.length(junk) == 1000
            then x
            else fallback

let sized (xs: List(Str)) =
    (let n = Ashes.Collection.List.length(xs)
    in
        given (extra: Int) -> n + extra + Ashes.Collection.List.length(xs) - 1000)

let use g = g(counts)(0)

let useText g = g(junk)("none")

let useSize g = g(junk)(2)

let flipped f x y = f(y)(x)

let wrapped (u: Int) = useText(headOf)

let recursive loop (i: Int) (acc: Int) =
    if i == 0
    then acc
    else loop(i - 1)(acc + use(joined))

let recursive keep (i: Int) (acc: List(Str)) =
    if i == 0
    then acc
    else keep(i - 1)(useText(headOf) :: acc)

let recursive width (xs: List(Str)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> width(rest)(acc + Ashes.Text.byteLength(x))

let held = keep(1000)([])

let first = use(joined)

let second = use(joined)

let text = useText(headOf)

let again = wrapped(1)

let size = useSize(sized)

let turned = flipped(sized)(3)(junk)

let noise = churn(1000)([])

let late = useText(headOf)

Ashes.IO.print(usedThunk(0) + " " + num(first) + " " + num(second) + " " + text + " " + again + " " + num(size) + " " + num(turned) + " " + num(Ashes.Collection.List.length(junk)) + " " + num(loop(0)(0)) + " " + num(loop(1)(0)) + " " + num(loop(1000)(0)) + " " + late + " " + num(width(held)(0)) + " " + num(Ashes.Collection.List.length(noise)))

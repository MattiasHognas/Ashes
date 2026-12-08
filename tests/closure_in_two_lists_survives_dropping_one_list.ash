// expect: 1492 18893
// One closure stored in two lists; the first list is dropped, the second list's closures are called
let adder (s: Str) =
    given (k: Int) -> k + Ashes.Text.byteLength(s)

let recursive build (n: Int) (left: List(Int -> Int)) (right: List(Int -> Int)) =
    if n == 0
    then (left, right)
    else
        let f = adder("word" + Ashes.Text.fromInt(n))
        in build(n - 1)(f :: left)(f :: right)

let recursive apply (fs: List(Int -> Int)) (t: Int) =
    match fs with
        | [] -> t
        | f :: rest -> apply(rest)(t + f(1))

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz"))

let kept =
    match build(200)([])([]) with
        | (left, right) ->
            if apply(left)(0) > 0
            then right
            else []

let spent = noise(1000)(0)

Ashes.IO.print(Ashes.Text.fromInt(apply(kept)(0)) + " " + Ashes.Text.fromInt(spent))

// expect: 7 hello
// Two mutually recursive pairs run as dispatch loops whose walking member only takes its list
// parameter apart. Each walks a fresh list and returns a part of it (a tail inside a tuple, a
// string head): the parts stay valid after a thousand further allocations.
let recursive build (n: Int) (acc: List(Int)) =
    if n == 0
    then acc
    else build(n - 1)(n :: acc)

let recursive dropUntil (temps: List(Int)) (limit: Int) =
    match temps with
        | [] -> (0, [])
        | t :: rest ->
            if t == limit
            then (t, rest)
            else dropUntil(rest)(limit)
and refill (n: Int) (limit: Int) =
    match build(n)([]) with
        | [] -> (0, [])
        | fresh -> dropUntil(fresh)(limit)

let recursive names (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else names(n - 1)("w" + Ashes.Text.fromInt(n) :: acc)

let recursive pick (xs: List(Str)) (k: Int) =
    match xs with
        | [] -> "none"
        | x :: rest ->
            if k == 0
            then x
            else pick(rest)(k - 1)
and start (k: Int) (z: Int) =
    match names(5)([]) with
        | [] -> "empty"
        | fresh -> pick(fresh)(k)

let recursive churn (i: Int) (acc: List(Str)) =
    if i == 0
    then Ashes.Collection.List.length(acc)
    else churn(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive sum (xs: List(Int)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> sum(rest)(acc + x)

let a = refill(4)(3)

let w = start(2)(0)

let spent = churn(1000)([])

let total =
    match a with
        | (_, xs) -> sum(xs)(0) + spent / 1000 + 2

Ashes.IO.print(Ashes.Text.fromInt(total) + " " + (if w == "w3"
then "hello"
else w))

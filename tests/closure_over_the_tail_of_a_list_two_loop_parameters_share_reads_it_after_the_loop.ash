// expect: 4r33 486 1000
let num (n: Int) = Ashes.Text.fromInt(n)

let join xs = Ashes.Text.join(",")(xs)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + num(n) :: acc)

let recursive last (xs: List(Str)) (previous: List(Str)) (n: Int) =
    match xs with
        | [] ->
            given (k: Int) -> num(k) + join(previous)
        | _ :: tail ->
            if n == 0
            then
                given (k: Int) ->
                    num(k) + join(tail) + num(Ashes.Collection.List.length(previous))
            else last(tail)(xs)(n - 1)

let recursive keep n acc =
    if n == 0
    then acc
    else keep(n - 1)(last(["a" + num(n), "b" + num(n), "d" + num(n)])([])(1) :: acc)

let recursive lengths fs acc =
    match fs with
        | [] -> acc
        | f :: tail ->
            lengths(tail)(acc + Ashes.Text.byteLength(f(1)))

let one = last(["p" + num(1), "q" + num(2), "r" + num(3)])([])(1)

let kept = keep(99)([])

let noise =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(one(4) + " " + num(lengths(kept)(0)) + " " + num(noise))

// expect: 4r3 1000 123
let num (n: Int) = Ashes.Text.fromInt(n)

let join xs = Ashes.Text.join(",")(xs)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + num(n) :: acc)

let recursive early (xs: List(Str)) (n: Int) =
    match xs with
        | [] ->
            given (k: Int) -> num(k)
        | _ :: tail ->
            let read =
                given (k: Int) -> num(k) + join(tail)
            in
                if n == 0
                then read
                else early(tail)(n - 1)

let recursive keep n acc =
    if n == 0
    then acc
    else keep(n - 1)(early(["a" + num(n), "b" + num(n)])(0) :: acc)

let recursive lengths fs acc =
    match fs with
        | [] -> acc
        | f :: tail ->
            lengths(tail)(acc + Ashes.Text.byteLength(f(1)))

let before = early(["p" + num(1), "q" + num(2), "r" + num(3)])(1)

let kept = keep(33)([])

let noise =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(before(4) + " " + num(noise) + " " + num(lengths(kept)(0)))

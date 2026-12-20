// expect: 6415
// A cell consed onto a producer's counted list of a constructor type the contract does not admit
// (`fresh(k) = Skip :: mk(k)`) stores an arena copy of that list, and the counted original is released.

type Op =
    | Read(Int, Int)
    | Skip

let recursive mk (i: Int) =
    if i == 0
    then []
    else Read(i)(0) :: mk(i - 1)

let fresh (k: Int) = Skip :: mk(k)

let twice (k: Int) = Skip :: Skip :: mk(k)

let recursive sum (xs: List(Op)) (n: Int) =
    match xs with
        | [] -> n
        | Read(a, b) :: rest -> sum(rest)(n + a + b)
        | Skip :: rest -> sum(rest)(n + 100)

let recursive churn (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        churn(i - 1)(acc + sum(mk(3))(0))

let wrap (k: Int) = (fresh(k), twice(k + 1))

let kept = fresh(3)

let pair = wrap(2)

let noise = churn(1000)(0)

match pair with
    | (a, b) ->
        sum(kept)(0) + sum(a)(0) + sum(b)(0) + noise
        |> Ashes.Text.fromInt
        |> Ashes.IO.print

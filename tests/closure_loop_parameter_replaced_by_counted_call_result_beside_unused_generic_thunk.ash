// expect: 123|123123|1000
let thunk f x =
    given (_u) -> f(x)

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll (acc: Str) (xs: List(Str)) =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (u: Unit) -> joinAll("")(xs))

let recursive go (i: Int) (acc: Unit -> Str) =
    if i <= 0
    then acc(Unit)
    else
        i + 2
        |> mk
        |> go(i - 1)

let recursive pick (i: Int) (acc: Unit -> Str) =
    if i <= 0
    then acc
    else
        if i == 2
        then pick(i - 1)(acc)
        else
            i + 2
            |> mk
            |> pick(i - 1)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let out =
    1
    |> mk
    |> go(3)

let picked =
    1
    |> mk
    |> pick(3)

let picked2 =
    1
    |> mk
    |> pick(2)

let churned = churn(1000)([])

Ashes.IO.print(out + "|" + picked2(Unit) + picked(Unit) + "|" + Ashes.Text.fromInt(churned))

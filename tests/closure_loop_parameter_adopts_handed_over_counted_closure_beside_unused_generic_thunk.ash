// expect: 1|1234|98731|1000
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

let recursive replaced (i: Int) (acc: Unit -> Str) =
    if i <= 0
    then acc(Unit)
    else
        replaced(i - 1)(given (u: Unit) -> Ashes.Text.fromInt(i))

let recursive kept (i: Int) (acc: Unit -> Str) =
    if i <= 0
    then acc
    else
        if i == 2
        then kept(i - 1)(acc)
        else
            kept(i - 1)(given (u: Unit) -> acc(Unit) + Ashes.Text.fromInt(i))

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let first =
    4
    |> mk
    |> replaced(3)

let returned =
    4
    |> mk
    |> kept(0)

let wrapped =
    kept(3)(given (u: Unit) -> "987")

let churned = churn(1000)([])

Ashes.IO.print(first + "|" + returned(Unit) + "|" + wrapped(Unit) + "|" + Ashes.Text.fromInt(churned))

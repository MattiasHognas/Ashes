// expect: Ord3!:4,5@s3|Eq3!:9@e3| 18893
type Con =
    | name: Str
    | args: List(Int)

type Holder =
    | demands: List((Con, Str))
    | tag: Str

let recursive bump (k: Int) (xs: List(Int)) =
    match xs with
        | [] -> []
        | x :: rest -> x + k :: bump(k)(rest)

let recursive resolve k demands =
    match demands with
        | [] -> []
        | (Con { name = n, args = a }, stage) :: rest -> (Con(name = n + "!", args = bump(k)(a)), stage) :: resolve(k)(rest)

let fresh (n: Int) = Holder(demands = [(Con(name = "Ord" + Ashes.Text.fromInt(n), args = [n - 2, n - 1]), "s" + Ashes.Text.fromInt(n)), (Con(name = "Eq" + Ashes.Text.fromInt(n), args = [6]), "e" + Ashes.Text.fromInt(n))], tag = "t" + Ashes.Text.fromInt(n))

let resolvedOf (n: Int) =
    (let holder = fresh(n)
    in resolve(n)(holder.demands))

let recursive ints (xs: List(Int)) =
    match xs with
        | [] -> ""
        | x :: [] -> Ashes.Text.fromInt(x)
        | x :: rest -> Ashes.Text.fromInt(x) + "," + ints(rest)

let recursive describe (xs: List((Con, Str))) =
    match xs with
        | [] -> ""
        | (Con { name = n, args = a }, s) :: rest -> n + ":" + ints(a) + "@" + s + "|" + describe(rest)

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz"))

let recursive churn (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        churn(n - 1)(acc + Ashes.Collection.List.length(resolvedOf(n)))

let result = resolvedOf(3)

let spent = noise(1000)(0)

let total = churn(50)(0)

Ashes.IO.print(describe(result) + " " + Ashes.Text.fromInt(spent + total - 100))

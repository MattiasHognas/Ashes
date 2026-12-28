// expect: jt3,t4t3+t4|j|jt4,t5t4+t5|jj-j|52
type R =
    | Jobs(List(Str))
    | Name(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

let ls i =
    if i % 3 == 2
    then []
    else [tx(i), tx(i + 1)]

let show v =
    match v with
        | Name(s) -> s
        | Jobs(js) -> "j" + Ashes.Text.join(",")(js)

// The list goes into the next state's constructor and is the state beside it as well.
let recursive beside i n (st: R) (js: List(Str)) =
    if i == n
    then show(st) + Ashes.Text.join("+")(js)
    else
        let w = ls(i)
        in beside(i + 1)(n)(Jobs(w))(w)

// Two constructors over the same list.
let recursive twice i n (st: R) (old: R) =
    if i == n
    then show(st) + show(old)
    else
        let w = ls(i)
        in twice(i + 1)(n)(Jobs(w))(Jobs(w))

let recursive rounds i acc =
    if i == 4
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(beside(0)(i)(Name("x"))([])) + Ashes.Text.byteLength(twice(0)(i)(Name("x"))(Name("y"))))

let total =
    0
    |> rounds(0)
    |> Ashes.Text.fromInt

[beside(0)(4)(Name("x"))([]), beside(2)(3)(Name("x"))([]), beside(0)(5)(Name("x"))([]), twice(0)(3)(Name("x"))(Name("y")) + "-" + show(2
|> ls
|> Jobs), total]
|> Ashes.Text.join("|")
|> Ashes.IO.print

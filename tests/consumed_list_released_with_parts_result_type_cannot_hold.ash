// expect: 25 n1,n3,n5,n7, 2100
type Ins =
    | Load(Str, Int)
    | Other

let recursive targets (instructions: List(Ins)) (acc: List(Int)) =
    match instructions with
        | [] -> acc
        | instruction :: rest ->
            match instruction with
                | Load(_name, slot) -> targets(rest)(slot :: acc)
                | Other -> targets(rest)(acc)

let recursive names (instructions: List(Ins)) (acc: List(Str)) =
    match instructions with
        | [] -> acc
        | instruction :: rest ->
            match instruction with
                | Load(name, _slot) -> names(rest)(name :: acc)
                | Other -> names(rest)(acc)

let nm (i: Int) = "n" + Ashes.Text.fromInt(i)

let recursive mk (i: Int) =
    if i == 0
    then []
    else
        if i % 2 == 0
        then Other :: mk(i - 1)
        else
            Load(nm(i))(i) :: mk(i - 1)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(nm(n) :: acc)

let recursive sum (xs: List(Int)) =
    match xs with
        | [] -> 0
        | x :: rest -> x + sum(rest)

let recursive join (xs: List(Str)) =
    match xs with
        | [] -> ""
        | x :: rest -> x + "," + join(rest)

let a =
    targets(mk(9))([])

let b =
    names(mk(7))([])

let other = churn(1000)([])

let recursive repeat (n: Int) (total: Int) =
    if n == 0
    then total
    else
        repeat(n - 1)(total + sum(targets(mk(n % 10))([])) + Ashes.Collection.List.length(names(mk(n % 10))([])))

Ashes.IO.print(Ashes.Text.fromInt(sum(a)) + " " + join(b) + " " + Ashes.Text.fromInt(other + repeat(100)(0)))

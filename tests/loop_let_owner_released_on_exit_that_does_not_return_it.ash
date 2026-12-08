// expect: 0 4 n3;n2;n1;;
let recursive copy (xs: List(List(Str))) =
    match xs with
        | [] -> []
        | x :: rest -> x :: copy(rest)

let recursive go (order: List(Str)) (component: List(Str)) (components: List(List(Str))) =
    (let finished = copy(component :: components)
    in
        match order with
            | [] -> finished
            | head :: tail ->
                if head == "stop"
                then []
                else go(tail)([head])(finished))

let nm (i: Int) = "n" + Ashes.Text.fromInt(i)

let recursive names (i: Int) (acc: List(Str)) =
    if i == 0
    then acc
    else names(i - 1)(nm(i) :: acc)

let recursive joinAll (xs: List(List(Str))) (acc: Str) =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(rest)(acc + Ashes.Text.join(",")(x) + ";")

let cut =
    go(names(2)(["stop"]))([])([])

let whole =
    go(names(3)([]))([])([])
in
    Ashes.IO.print(Ashes.Text.fromInt(Ashes.Collection.List.length(cut)) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(whole)) + " " + joinAll(whole)(""))

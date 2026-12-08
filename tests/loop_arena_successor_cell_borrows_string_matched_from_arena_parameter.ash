// expect: [n5,][n4,][n3,][n2,][n1,] 1000
let recursive cat (xs: List(Str)) (s: Str) =
    match xs with
        | [] -> s
        | x :: rest -> cat(rest)(s + x + ",")

let recursive show (xs: List(List(Str))) (s: Str) =
    match xs with
        | [] -> s
        | c :: rest -> show(rest)(s + "[" + cat(c)("") + "]")

let recursive sccs (order: List(Str)) (stack: List(Str)) (component: List(Str)) (components: List(List(Str))) =
    match stack with
        | name :: more -> sccs(order)(more)(name :: component)(components)
        | [] ->
            let finished =
                match component with
                    | [] -> components
                    | _ -> component :: components
            in
                match order with
                    | [] -> finished
                    | head :: tail -> sccs(tail)([head])([])(finished)

let nm (i: Int) = "n" + Ashes.Text.fromInt(i)

let recursive names (i: Int) (acc: List(Str)) =
    if i == 0
    then acc
    else names(i - 1)(nm(i) :: acc)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(nm(n) :: acc)

let keep =
    sccs(names(5)([]))([])([])([])

let n = churn(1000)([])

Ashes.IO.print(show(keep)("") + " " + Ashes.Text.fromInt(n))

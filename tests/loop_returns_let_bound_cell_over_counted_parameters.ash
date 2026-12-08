// expect: 1000 n4b,n4a,n4;n3b,n3a,n3;n2b,n2a,n2;n1b,n1a,n1;; 1000
let recursive sccs (order: List(Str)) (stack: List(Str)) (component: List(Str)) (components: List(List(Str))) =
    match stack with
        | name :: more -> sccs(order)(more)(name :: component)(components)
        | [] ->
            let finished = component :: components
            in
                match order with
                    | [] -> finished
                    | head :: tail -> sccs(tail)([head, head + "a", head + "b"])([])(finished)

let nm (i: Int) = "n" + Ashes.Text.fromInt(i)

let recursive names (i: Int) (acc: List(Str)) =
    if i == 0
    then acc
    else names(i - 1)(nm(i) :: acc)

let recursive churn (i: Int) (acc: List(Str)) =
    if i == 0
    then Ashes.Collection.List.length(acc)
    else churn(i - 1)("x" + Ashes.Text.fromInt(i) :: acc)

let recursive joinAll (xs: List(List(Str))) (acc: Str) =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(rest)(acc + Ashes.Text.join(",")(x) + ";")

let recursive many (i: Int) (total: Int) =
    if i == 0
    then total
    else
        many(i - 1)(total + Ashes.Collection.List.length(sccs(names(4)([]))([])([])([])))

let result =
    sccs(names(4)([]))([])([])([])

let spent = churn(1000)([])
in
    Ashes.IO.print(Ashes.Text.fromInt(spent) + " " + joinAll(result)("") + " " + Ashes.Text.fromInt(many(200)(0)))

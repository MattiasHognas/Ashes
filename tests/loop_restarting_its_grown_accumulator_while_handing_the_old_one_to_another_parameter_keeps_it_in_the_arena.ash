// expect: 2000 6000 n2000,n2000,n2000, 1000
// A loop grows one parameter by cells over strings matched out of another and, on its other edge,
// starts it afresh with a cell over the next name while handing the grown list, through two lets,
// into a list of lists. The fresh start is no reset site there: placed on the reference-counted
// heap, the grown list was stored into the arena cells of the list of lists, which never released
// it (six cells per name). Read after 1,000 further allocations.
let recursive cat (xs: List(Str)) (s: Str) =
    match xs with
        | [] -> s
        | x :: rest -> cat(rest)(s + x + ",")

let recursive total (xs: List(List(Str))) (n: Int) =
    match xs with
        | [] -> n
        | c :: rest -> total(rest)(n + Ashes.Collection.List.length(c))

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
                    | head :: tail ->
                        let again = finished
                        in
                            let twice = again
                            in sccs(tail)([head, head])(head :: [])(twice)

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
    sccs(names(2000)([]))([])([])([])

let n = churn(1000)([])

let first =
    match keep with
        | [] -> ""
        | c :: _ -> cat(c)("")

Ashes.IO.print(Ashes.Text.fromInt(Ashes.Collection.List.length(keep)) + " " + Ashes.Text.fromInt(total(keep)(0)) + " " + first + " " + Ashes.Text.fromInt(n))

// expect: xy,a1,b1,a1,xy 8
let recursive uq (paths: List(Str)) (seen: List(Str)) =
    match paths with
        | [] -> seen
        | p :: rest ->
            if Ashes.Text.byteLength(p) > 99
            then uq(rest)(seen)
            else
                match seen with
                    | s :: _ -> s :: uq(rest)(p :: seen)
                    | [] -> p :: uq(rest)(p :: seen)

let recursive revS (xs: List(Str)) (acc: List(Str)) =
    match xs with
        | [] -> acc
        | x :: rest -> revS(rest)(x :: acc)

let recursive churn (i: Int) (acc: List(Str)) =
    if i == 0
    then Ashes.Collection.List.length(acc)
    else churn(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll (xs: List(Str)) (acc: Str) =
    match xs with
        | [] -> acc
        | x :: rest ->
            joinAll(rest)(if acc == ""
            then x
            else acc + "," + x)

let kept =
    uq(revS(["b" + Ashes.Text.fromInt(1), "a" + Ashes.Text.fromInt(1)])([]))(["x" + "y"])

let spent = churn(1000)([])

Ashes.IO.print(joinAll(kept)("") + " " + Ashes.Text.fromInt(spent / 1000 + 7))

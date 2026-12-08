// expect: w5,w4,w3,w2,w1 2000 3,1
// A generic walk in a mutual-recursion pair returns a string part of a fresh list it was handed; the
// part the scope copies out is released behind the copy and the result stays valid after churn.
let recursive names (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else names(n - 1)("w" + Ashes.Text.fromInt(n) :: acc)

let recursive pick xs k =
    match xs with
        | [] -> "none"
        | x :: rest ->
            if k == 0
            then x
            else pick(rest)(k - 1)
and start (k: Int) (z: Int) =
    match names(5)([]) with
        | [] -> "empty"
        | fresh -> pick(fresh)(k)

let recursive churn (i: Int) (acc: List(Str)) =
    if i == 0
    then Ashes.Collection.List.length(acc)
    else churn(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive picks (i: Int) (acc: List(Str)) =
    if i == 5
    then acc
    else picks(i + 1)(start(i)(0) :: acc)

let w = picks(0)([])

let spent = churn(1000)([])

let recursive pickAny xs k =
    match xs with
        | [] -> []
        | x :: rest ->
            if k == 0
            then x
            else pickAny(rest)(k - 1)
and startAny (k: Int) (z: Int) =
    match [[1, 2], [3, k], [5]] with
        | [] -> []
        | fresh -> pickAny(fresh)(k)

let v = startAny(1)(0)

let spent2 = churn(1000)([])

Ashes.IO.print(Ashes.Text.join(",")(w) + " " + Ashes.Text.fromInt(spent + spent2) + " " + Ashes.Text.join(",")(Ashes.Collection.List.map(given (i) -> Ashes.Text.fromInt(i))(v)))

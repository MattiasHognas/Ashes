// expect: 2
let recursive uq (paths: List(Str)) (seen: List(Str)) =
    match paths with
        | [] -> []
        | p :: rest ->
            if Ashes.Text.byteLength(p) > 99
            then uq(rest)(seen)
            else p :: uq(rest)(p :: seen)

let recursive revS (xs: List(Str)) (acc: List(Str)) =
    match xs with
        | [] -> acc
        | x :: rest -> revS(rest)(x :: acc)

let one (u: Int) =
    []
    |> uq(revS(["a" + Ashes.Text.fromInt(u), "b" + Ashes.Text.fromInt(u)])([]))
    |> Ashes.Collection.List.length

let recursive go (i: Int) (n: Int) =
    if i == 0
    then n
    else go(i - 1)(n + one(i))

0
|> go(1)
|> Ashes.IO.print

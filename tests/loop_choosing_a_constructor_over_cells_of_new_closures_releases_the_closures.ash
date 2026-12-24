// expect: h|t2|t8|k#h|t2+t3|t8+t9|k#h|t2|t8|k#h|t2|t8|k#500
// `Box(made(i) :: [])` in an arm beside the state: the list written with cells instead of as a literal.
type Box =
    | Box(List(Unit -> Str))
    | Hollow

let tx i = "t" + Ashes.Text.fromInt(i)

let made i =
    (let s = tx(i)
    in
        given (u: Unit) -> s)

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(tx(n) :: acc)

let call (f: Unit -> Str) = f(Unit)

let show v =
    match v with
        | Box(fs) ->
            fs
            |> Ashes.Collection.List.map(call)
            |> Ashes.Text.join("+")
        | Hollow -> "h"

let recursive one i n st =
    if i == n
    then st
    else
        one(i + 1)(n)(if i % 3 == 1
        then st
        else Box(made(i) :: []))

let recursive two i n st =
    if i == n
    then st
    else
        two(i + 1)(n)(if i % 3 == 1
        then st
        else Box(made(i) :: [made(i + 1)]))

let recursive emptied i n st =
    if i == n
    then st
    else
        emptied(i + 1)(n)(if i % 3 == 1
        then Hollow
        else Box(made(i) :: []))

let recursive matched i n st =
    if i == n
    then st
    else
        matched(i + 1)(n)(match i % 3 with
            | 1 -> st
            | 2 -> Box(made(i) :: [])
            | _ ->
                Box((given (u: Unit) -> tx(i)) :: []))

let old =
    Box([given (u: Unit) -> "k"])

let row vs =
    vs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join("|")

let r1 = row([one(0)(0)(Hollow), one(0)(3)(Hollow), one(0)(9)(Hollow), one(9)(9)(old)])

let r2 = row([two(0)(0)(Hollow), two(0)(3)(Hollow), two(0)(9)(Hollow), two(9)(9)(old)])

let r3 = row([emptied(0)(0)(Hollow), emptied(0)(3)(Hollow), emptied(0)(9)(Hollow), emptied(9)(9)(old)])

let r4 = row([matched(0)(0)(Hollow), matched(0)(3)(Hollow), matched(0)(9)(Hollow), matched(9)(9)(old)])

let rows = Ashes.Text.join("#")([r1, r2, r3, r4])

let noise =
    []
    |> burn(500)
    |> Ashes.Collection.List.length

Ashes.IO.print(rows + "#" + Ashes.Text.fromInt(noise))

// expect: h|t2|t8|k#h|t2|t8|k#h|h|t7|k#h|t2|t8|k#h|t2|t8|k#h|t0|t0|k#500
// Holders of a list of closures chosen for the next state: a helper's result, one built in the arm, an
// empty one, the old state, or the old state under another name.
type Box =
    | Box(List(Unit -> Str))
    | Hollow

let tx i = "t" + Ashes.Text.fromInt(i)

let made i =
    (let s = tx(i)
    in
        given (u: Unit) -> s)

let boxed xs = Box(xs)

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(tx(n) :: acc)

let call (f: Unit -> Str) = f(Unit)

let show v =
    match v with
        | Box([]) -> "h"
        | Box(fs) ->
            fs
            |> Ashes.Collection.List.map(call)
            |> Ashes.Text.join("+")
        | Hollow -> "h"

let recursive three i n st =
    if i == n
    then st
    else
        three(i + 1)(n)(match i % 3 with
            | 1 -> st
            | 2 -> boxed([made(i)])
            | _ -> Box([made(i)]))

let recursive both i n st =
    if i == n
    then st
    else
        both(i + 1)(n)(if i % 3 == 1
        then boxed([made(i)])
        else Box([made(i)]))

let recursive empties i n st =
    if i == n
    then st
    else
        empties(i + 1)(n)(if i % 3 == 1
        then boxed([made(i)])
        else
            if i % 3 == 2
            then Box([])
            else st)

let recursive named i n st =
    if i == n
    then st
    else
        named(i + 1)(n)(let q = st
        in
            if i % 3 == 1
            then q
            else boxed([made(i)]))

let recursive listed i n st =
    if i == n
    then st
    else
        listed(i + 1)(n)(let q = st
        in
            if i % 3 == 1
            then q
            else
                let xs = [made(i)]
                in Box(xs))

let recursive kept i n st =
    if i == n
    then st
    else
        kept(i + 1)(n)(if i % 3 == 1
        then st
        else
            match st with
                | Box(f :: _) -> Box(f :: [])
                | _ -> boxed([made(i)]))

let old =
    Box([given (u: Unit) -> "k"])

let row vs =
    vs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join("|")

let r1 = row([three(0)(0)(Hollow), three(0)(3)(Hollow), three(0)(9)(Hollow), three(9)(9)(old)])

let r2 = row([both(0)(0)(Hollow), both(0)(3)(Hollow), both(0)(9)(Hollow), both(9)(9)(old)])

let r3 = row([empties(0)(0)(Hollow), empties(0)(3)(Hollow), empties(0)(8)(Hollow), empties(9)(9)(old)])

let r4 = row([named(0)(0)(Hollow), named(0)(3)(Hollow), named(0)(9)(Hollow), named(9)(9)(old)])

let r5 = row([listed(0)(0)(Hollow), listed(0)(3)(Hollow), listed(0)(9)(Hollow), listed(9)(9)(old)])

let r6 = row([kept(0)(0)(Hollow), kept(0)(3)(Hollow), kept(0)(9)(Hollow), kept(9)(9)(old)])

let rows = Ashes.Text.join("#")([r1, r2, r3, r4, r5, r6])

let noise =
    []
    |> burn(500)
    |> Ashes.Collection.List.length

Ashes.IO.print(rows + "#" + Ashes.Text.fromInt(noise))

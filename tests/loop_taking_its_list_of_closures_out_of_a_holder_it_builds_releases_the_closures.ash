// expect: |t2|t8|k#|t2|t8|k#|t3|t9|k#|t3|t9|k#|t2+t2|t8+t8|k#500
// The next state is a list of closures matched out of a record or a list of lists built that round. The
// loop's result is used after the loop returned, and a round without a new list keeps the old one.
type Registry =
    | names: List(Unit -> Str)
    | depth: Int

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

let show fs =
    fs
    |> Ashes.Collection.List.map(call)
    |> Ashes.Text.join("+")

let recursive read i n st =
    if i == n
    then st
    else
        read(i + 1)(n)(match Registry(names = [made(i)], depth = i) with
            | Registry(xs, _) -> xs)

let recursive chosen i n st =
    if i == n
    then st
    else
        chosen(i + 1)(n)(if i % 3 == 1
        then st
        else
            match Registry(names = [made(i)], depth = i) with
                | Registry(xs, _) -> xs)

let recursive second i n st =
    if i == n
    then st
    else
        second(i + 1)(n)(match [[made(i)], [made(i + 1)]] with
            | _ :: x :: _ -> x
            | _ -> [])

let recursive secondChosen i n st =
    if i == n
    then st
    else
        secondChosen(i + 1)(n)(if i % 3 == 1
        then st
        else
            match [[made(i)], [made(i + 1)]] with
                | _ :: x :: _ -> x
                | _ -> [])

let recursive twice i n st =
    if i == n
    then st
    else
        twice(i + 1)(n)(match Registry(names = [made(i)], depth = i) with
            | Registry(f :: _, _) -> [f, f]
            | Registry(xs, _) -> xs)

let old =
    [given (u: Unit) -> "k"]

let row vs =
    vs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join("|")

let r1 = row([read(0)(0)([]), read(0)(3)([]), read(0)(9)([]), read(9)(9)(old)])

let r2 = row([chosen(0)(0)([]), chosen(0)(3)([]), chosen(0)(9)([]), chosen(9)(9)(old)])

let r3 = row([second(0)(0)([]), second(0)(3)([]), second(0)(9)([]), second(9)(9)(old)])

let r4 = row([secondChosen(0)(0)([]), secondChosen(0)(3)([]), secondChosen(0)(9)([]), secondChosen(9)(9)(old)])

let r5 = row([twice(0)(0)([]), twice(0)(3)([]), twice(0)(9)([]), twice(9)(9)(old)])

let rows = Ashes.Text.join("#")([r1, r2, r3, r4, r5])

let noise =
    []
    |> burn(500)
    |> Ashes.Collection.List.length

Ashes.IO.print(rows + "#" + Ashes.Text.fromInt(noise))

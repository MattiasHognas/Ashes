// expect: t2:c1,c2,t2;z;t4|t2:c1,c2,t2;z;t4|t6:t6|t2:c1,c2,t2;z;t4:2|t2:c1,c2,t2:2|t4:3#//:0/:0/:0|t8;z;t10:c1,t10/t10:c1,t10/t8;z;t10:c1,t10:8/t8:8/t8:3#2907
type Item =
    | Name(Str)
    | Two(Str, List(Str))
    | Zero

type Wide =
    | Wide(List(Item), Str)
    | Thin

type Registry =
    | items: List(Item)
    | depth: Int

let text i = "t" + Ashes.Text.fromInt(i)

let recursive grown k n acc =
    match n with
        | 0 -> acc
        | _ -> grown(k)(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let item i =
    match i % 4 with
        | 0 ->
            i
            |> text
            |> Name
        | 2 ->
            [text(i)]
            |> grown(i)(i % 3)
            |> Two(text(i))
        | _ -> Zero

let items i =
    if i % 5 == 4
    then []
    else [item(i), item(i + 1), item(i + 2)]

let wide i =
    if i % 4 == 3
    then Thin
    else
        i
        |> text
        |> Wide(items(i))

let showItem r =
    match r with
        | Name(s) -> s
        | Two(s, js) -> s + ":" + Ashes.Text.join(",")(js)
        | Zero -> "z"

let show v =
    v
    |> Ashes.Collection.List.map(showItem)
    |> Ashes.Text.join(";")

let showRegistry (r: Registry) = show(r.items) + ":" + Ashes.Text.fromInt(r.depth)

let recursive whole i n st =
    if i == n
    then st
    else
        whole(i + 1)(n)(match wide(i) with
            | Wide(xs, _) -> xs
            | Thin -> st)

let recursive tail i n st =
    if i == n
    then st
    else
        tail(i + 1)(n)(match i
        |> text
        |> Wide([item(i), item(i + 2)]) with
            | Wide(_ :: t, _) -> t
            | _ -> st)

let recursive intoRecord i n st =
    if i == n
    then st
    else
        intoRecord(i + 1)(n)(match wide(i) with
            | Wide(xs, _) -> Registry(items = xs, depth = i)
            | Thin -> st)

let recursive bound i n st =
    if i == n
    then st
    else
        bound(i + 1)(n)(let r = Registry(items = [item(i)], depth = i)
        in r)

let recursive updated i n st =
    if i == n
    then st
    else
        updated(i + 1)(n)((match (Registry(items = [item(i)], depth = i), i) with
            | (r, _) -> r with depth = 3))

let none = Registry(items = [], depth = 0)

let all n =
    Ashes.Text.join("/")([[]
    |> whole(0)(n)
    |> show, []
    |> tail(0)(n)
    |> show, none
    |> intoRecord(0)(n)
    |> showRegistry, none
    |> bound(0)(n)
    |> showRegistry, none
    |> updated(0)(n)
    |> showRegistry])

let kept = [whole(0)(3)([]), whole(0)(4)([]), tail(0)(5)([])]

let keptRecords = [intoRecord(0)(4)(none), bound(0)(3)(none), updated(0)(5)(none)]

let noise =
    []
    |> grown(1)(1000)
    |> Ashes.Collection.List.length

let recursive rounds i acc =
    if i == 50
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(all(i % 7)))

Ashes.IO.print(Ashes.Text.join("|")(Ashes.Collection.List.map(show)(kept)) + "|" + Ashes.Text.join("|")(Ashes.Collection.List.map(showRegistry)(keptRecords)) + "#" + all(0) + "|" + all(9) + "#" + Ashes.Text.fromInt(noise + rounds(0)(0)))

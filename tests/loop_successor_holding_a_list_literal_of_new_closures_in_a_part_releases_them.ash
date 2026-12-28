// expect: t3,t4|St2|t2;t3,t4#//n//:0|t6,t7/t7/St6/t7;t8,t9/t7:7#2148
type Box =
    | Box(List(Unit -> Str))
    | Hollow

type Registry =
    | calls: List(Unit -> Str)
    | depth: Int

let text i = "t" + Ashes.Text.fromInt(i)

let made i =
    (let s = text(i)
    in
        given (u: Unit) -> s)

let call (f: Unit -> Str) = f(Unit)

let calls fs =
    fs
    |> Ashes.Collection.List.map(call)
    |> Ashes.Text.join(",")

let show v =
    match v with
        | Box(fs) -> calls(fs)
        | Hollow -> "h"

let showSome v =
    match v with
        | Some(b) -> "S" + show(b)
        | None -> "n"

let showLists v =
    v
    |> Ashes.Collection.List.map(calls)
    |> Ashes.Text.join(";")

let recursive record i n st =
    if i == n
    then st
    else
        record(i + 1)(n)(if i % 3 == 1
        then st
        else Registry(calls = [made(i), made(i + 1)], depth = i))

let recursive whole i n st =
    if i == n
    then st
    else whole(i + 1)(n)(Registry(calls = [made(i)], depth = i))

let recursive inside i n st =
    if i == n
    then st
    else
        inside(i + 1)(n)(if i % 2 == 0
        then Some(Box([made(i)]))
        else st)

let recursive nested i n st =
    if i == n
    then st
    else nested(i + 1)(n)([[made(i)], [made(i + 1), made(i + 2)]])

let recursive paired i n st =
    if i == n
    then st
    else paired(i + 1)(n)(([made(i)], i))

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(text(n) :: acc)

let none = Registry(calls = [], depth = 0)

let keptRecord = record(0)(5)(none)

let keptInside = inside(0)(4)(None)

let keptNested = nested(0)(3)([])

let noise =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

let showPaired v =
    match v with
        | (fs, i) -> calls(fs) + ":" + Ashes.Text.fromInt(i)

let showRegistry (r: Registry) = calls(r.calls)

let all n =
    Ashes.Text.join("/")([none
    |> record(0)(n)
    |> showRegistry, none
    |> whole(0)(n)
    |> showRegistry, None
    |> inside(0)(n)
    |> showSome, []
    |> nested(0)(n)
    |> showLists, ([], 0)
    |> paired(0)(n)
    |> showPaired])

let recursive rounds i acc =
    if i == 50
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(all(i % 7)))

Ashes.IO.print(calls(keptRecord.calls) + "|" + showSome(keptInside) + "|" + showLists(keptNested) + "#" + all(0) + "|" + all(8) + "#" + Ashes.Text.fromInt(noise + rounds(0)(0)))

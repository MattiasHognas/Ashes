// expect: t0|t2|t9|t3,t4|t0|t6|t3:3#t2/t3|t3/t3#3063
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

let boxed xs = Box(xs)

let registry n xs = Registry(calls = xs, depth = n)

let call (f: Unit -> Str) = f(Unit)

let calls fs =
    fs
    |> Ashes.Collection.List.map(call)
    |> Ashes.Text.join(",")

let show v =
    match v with
        | Box(fs) -> calls(fs)
        | Hollow -> "h"

let showRegistry v = calls(v.calls) + ":" + Ashes.Text.fromInt(v.depth)

let recursive byIf i n st =
    if i == n
    then st
    else
        byIf(i + 1)(n)(if i % 3 == 1
        then st
        else boxed([made(i)]))

let recursive byMatch i n st =
    if i == n
    then st
    else
        byMatch(i + 1)(n)(match i % 3 with
            | 1 -> st
            | _ -> boxed([made(i), made(i + 1)]))

let recursive record i n st =
    if i == n
    then st
    else
        record(i + 1)(n)(if i % 3 == 1
        then st
        else registry(i)([made(i)]))

let recursive throughLet i n st =
    if i == n
    then st
    else
        let r =
            if i % 3 == 1
            then st
            else boxed([made(i)])
        in throughLet(i + 1)(n)(r)

let recursive swapped i n st other =
    if i == n
    then show(st) + "/" + show(other)
    else
        swapped(i + 1)(n)(if i % 3 == 1
        then other
        else boxed([made(i)]))(st)

let recursive both i n st other =
    if i == n
    then show(st) + "/" + show(other)
    else
        both(i + 1)(n)(if i % 3 == 1
        then st
        else boxed([made(i)]))(if i % 2 == 0
        then st
        else other)

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(text(n) :: acc)

let kept =
    [byIf(0)(2)(Hollow), byIf(0)(3)(Hollow), [made(9)]
    |> boxed
    |> byIf(1)(2), byMatch(0)(5)(Hollow), throughLet(0)(2)(Hollow), throughLet(0)(8)(Hollow)]

let keptRecord =
    []
    |> registry(7)
    |> record(0)(5)

let noise =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

let recursive rounds i acc =
    if i == 100
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(show(byIf(0)(i % 7)(Hollow)) + show(byMatch(0)(i % 7)(Hollow)) + show(throughLet(0)(i % 7)(Hollow)) + showRegistry([]
        |> registry(7)
        |> record(0)(i % 7)) + swapped(0)(i % 7)(Hollow)(boxed([made(9)])) + both(0)(i % 7)(Hollow)(Hollow)))

Ashes.IO.print(Ashes.Text.join("|")(Ashes.Collection.List.map(show)(kept)) + "|" + showRegistry(keptRecord) + "#" + swapped(0)(5)(Hollow)(boxed([made(9)])) + "|" + both(0)(5)(Hollow)(Hollow) + "#" + Ashes.Text.fromInt(noise + rounds(0)(0)))

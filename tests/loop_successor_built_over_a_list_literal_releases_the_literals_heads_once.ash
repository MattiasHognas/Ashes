// expect: 5t5|5t5|t55|t5#0/0/0/0/0/h//|8t8/8t8/t88/t8,t98/t88/t8/t8;t9/t8;t8#2658
type Registry =
    | names: List(Str)
    | depth: Int

type Box =
    | Box(List(Unit -> Str))
    | Hollow

let text i = "t" + Ashes.Text.fromInt(i)

let keeping s =
    given (u: Unit) -> s

let made i =
    i
    |> text
    |> keeping

let call (f: Unit -> Str) = f(Unit)

let registry n xs = Registry(names = xs, depth = n)

let boxed xs = Box(xs)

let showPair v =
    match v with
        | (n, xs) -> Ashes.Text.fromInt(n) + Ashes.Text.join(",")(xs)

let showCalls v =
    match v with
        | (n, fs) ->
            Ashes.Text.fromInt(n) + Ashes.Text.join(",")(Ashes.Collection.List.map(call)(fs))

let showRegistry v = Ashes.Text.join(",")(v.names) + Ashes.Text.fromInt(v.depth)

let showBox v =
    match v with
        | Box(fs) ->
            fs
            |> Ashes.Collection.List.map(call)
            |> Ashes.Text.join(",")
        | Hollow -> "h"

let showNested v =
    v
    |> Ashes.Collection.List.map(Ashes.Text.join(","))
    |> Ashes.Text.join(";")

let recursive letTuple i n st =
    if i == n
    then st
    else
        letTuple(i + 1)(n)(let p = (i, [text(i)])
        in
            let q = p
            in q)

let recursive rebuiltTuple i n st =
    if i == n
    then st
    else
        rebuiltTuple(i + 1)(n)(match (i, [made(i)]) with
            | (k, fs) -> (k, fs))

let recursive matchedIntoRecord i n st =
    if i == n
    then st
    else
        matchedIntoRecord(i + 1)(n)(match (i, [text(i)]) with
            | (k, xs) -> Registry(names = xs, depth = k))

let recursive letIntoRecord i n st =
    if i == n
    then st
    else
        letIntoRecord(i + 1)(n)(let xs = [text(i), text(i + 1)]
        in Registry(names = xs, depth = i))

let recursive inlinedRecord i n st =
    if i == n
    then st
    else
        [text(i)]
        |> registry(i)
        |> inlinedRecord(i + 1)(n)

let recursive inlinedBox i n st =
    if i == n
    then st
    else
        inlinedBox(i + 1)(n)(if i % 3 == 1
        then st
        else boxed([made(i)]))

let recursive nestedLiteral i n st =
    if i == n
    then st
    else nestedLiteral(i + 1)(n)([[text(i)], [text(i + 1)]])

let recursive sharedLiteral i n st =
    if i == n
    then st
    else
        sharedLiteral(i + 1)(n)(let xs = [text(i)]
        in [xs, xs])

let all n =
    Ashes.Text.join("/")([(0, [])
    |> letTuple(0)(n)
    |> showPair, (0, [])
    |> rebuiltTuple(0)(n)
    |> showCalls, []
    |> registry(0)
    |> matchedIntoRecord(0)(n)
    |> showRegistry, []
    |> registry(0)
    |> letIntoRecord(0)(n)
    |> showRegistry, []
    |> registry(0)
    |> inlinedRecord(0)(n)
    |> showRegistry, Hollow
    |> inlinedBox(0)(n)
    |> showBox, []
    |> nestedLiteral(0)(n)
    |> showNested, []
    |> sharedLiteral(0)(n)
    |> showNested])

let keptPair = letTuple(0)(6)((0, []))

let keptCalls = rebuiltTuple(0)(6)((0, []))

let keptRegistry =
    []
    |> registry(0)
    |> matchedIntoRecord(0)(6)

let keptBox = inlinedBox(0)(6)(Hollow)

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(text(n) :: acc)

let noise =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

let recursive rounds i acc =
    if i == 50
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(all(i % 7)))

Ashes.IO.print(showPair(keptPair) + "|" + showCalls(keptCalls) + "|" + showRegistry(keptRegistry) + "|" + showBox(keptBox) + "#" + all(0) + "|" + all(9) + "#" + Ashes.Text.fromInt(noise + rounds(0)(0)))

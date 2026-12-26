// expect: 11 1=11 | 11 1=22 | 11 1=22,2=33,3=x | 11 k1=22
// A loop's state holds a closure beside a list literal of a pair, and the pair owns the text the
// closure answered. The next round's state shares the pair, and its text is read after the loop.
let textOf (n: Int) =
    (let pad = Ashes.Text.fromInt(n)
    in
        given (u: Unit) -> pad + pad)

type Pairs =
    | Pairs(Unit -> Str, List((Int, Str)))

type Keyed =
    | Keyed(Unit -> Str, List((Str, (Int, Str))))

let recursive passing (i: Int) (b: Pairs) =
    if i == 0
    then b
    else
        match b with
            | Pairs(f, _) ->
                [(i, f(Unit))]
                |> Pairs(f)
                |> passing(i - 1)

let recursive single (i: Int) (b: Pairs) =
    if i == 0
    then b
    else
        match b with
            | Pairs(f, _) ->
                (i, f(Unit)) :: []
                |> Pairs(textOf(i))
                |> single(i - 1)

let recursive growing (i: Int) (b: Pairs) =
    if i == 0
    then b
    else
        match b with
            | Pairs(f, old) ->
                (i, f(Unit)) :: old
                |> Pairs(textOf(i))
                |> growing(i - 1)

let recursive keyed (i: Int) (b: Keyed) =
    if i == 0
    then b
    else
        match b with
            | Keyed(f, _) ->
                [("k" + Ashes.Text.fromInt(i), (0, f(Unit)))]
                |> Keyed(textOf(i))
                |> keyed(i - 1)

let recursive filler (n: Int) acc =
    if n == 0
    then acc
    else filler(n - 1)(Ashes.Text.fromInt(n) + "-filler" :: acc)

let shown (b: Pairs) =
    (let size =
        []
        |> filler(50)
        |> Ashes.Collection.List.length
    in
        match b with
            | Pairs(f, xs) ->
                f(Unit) + " " + Ashes.Text.join(",")(Ashes.Collection.List.map(given (p) ->
                    match p with
                        | (i, s) -> Ashes.Text.fromInt(i) + "=" + s)(xs)) + (if size == 50
                then ""
                else "?"))

let shownKeyed (b: Keyed) =
    match b with
        | Keyed(f, (k, (_, s)) :: _) -> f(Unit) + " " + k + "=" + s
        | Keyed(f, []) -> f(Unit)

let start =
    given (u: Unit) -> "x"

Ashes.IO.print(shown([]
|> Pairs(textOf(1))
|> passing(4)) + " | " + shown([]
|> Pairs(start)
|> single(4)) + " | " + shown([]
|> Pairs(start)
|> growing(3)) + " | " + shownKeyed([]
|> Keyed(start)
|> keyed(3)))

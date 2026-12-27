// expect: 1440
// A call's counted result other than a text is passed straight to a capability operation: a list,
// a tuple, a byte buffer and a closure behind a unit result, a list the arm resumes with itself,
// and a text the arm resumes with inside an option, a tuple and a list. The arm borrows each
// argument; the perform site releases it behind a result that holds none of it or that it adopted,
// and keeps it in an owned slot behind an arena result that may point into it. One arm leaves a post
// reading the tuple after the resumed work. Over 20 handled rounds of four steps.
capability Op =
    | list : List(Int) -> Unit
    | pair : (Str, Int) -> Unit
    | bytes : Bytes -> Unit
    | apply : (Int -> Str) -> Unit
    | same : List(Str) -> List(Str)
    | wrap : Str -> Maybe(Str)
    | both : Str -> (Str, Int)
    | twice : Str -> List(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

let recursive mkList i =
    if i < 0
    then mkList(-i)
    else [i, i + 1]

let recursive mkPair i =
    if i < 0
    then mkPair(-i)
    else (tx(i), i)

let recursive mkBytes i =
    if i < 0
    then mkBytes(-i)
    else
        i
        |> tx
        |> Ashes.Byte.fromText

let recursive mkApply i =
    if i < 0
    then mkApply(-i)
    else
        let s = tx(i)
        in
            given (k) -> s + Ashes.Text.fromInt(k)

let recursive mkTexts i =
    if i < 0
    then mkTexts(-i)
    else [tx(i), tx(i + 1)]

let recursive mkText i =
    if i < 0
    then mkText(-i)
    else tx(i)

let unitStep i =
    (let a =
        i
        |> mkList
        |> Op.list
    in
        let b =
            i
            |> mkPair
            |> Op.pair
        in
            let c =
                i
                |> mkBytes
                |> Op.bytes
            in
                let d =
                    i
                    |> mkApply
                    |> Op.apply
                in 4)

let heapStep i =
    (let wrapped =
        match i
        |> mkText
        |> Op.wrap with
            | Some(s) -> Ashes.Text.byteLength(s)
            | None -> 0
    in
        let paired =
            match i + 1
            |> mkText
            |> Op.both with
                | (s, k) -> Ashes.Text.byteLength(s) + k
        in
            Ashes.Collection.List.length(i
            |> mkTexts
            |> Op.same) + Ashes.Collection.List.length(i + 2
            |> mkText
            |> Op.twice) + wrapped + paired)

let recursive loop i n acc =
    if i == n
    then acc
    else loop(i + 1)(n)(acc + unitStep(i) + heapStep(i))

let recursive rounds i acc =
    if i == 20
    then acc
    else
        rounds(i + 1)(acc + (handle loop(10)(14)(0) with
            | Op.list(a) -> resume(Unit)
            | Op.pair(a) ->
                match resume(Unit) with
                    | r ->
                        match a with
                            | (s, k) -> r + Ashes.Text.byteLength(s)
            | Op.bytes(a) -> resume(Unit)
            | Op.apply(a) -> resume(Unit)
            | Op.same(a) -> resume(a)
            | Op.wrap(a) -> resume(Some(a))
            | Op.both(a) -> resume((a, 1))
            | Op.twice(a) -> resume([a, a])
            | return(r) -> r))

0
|> rounds(0)
|> Ashes.Text.fromInt
|> Ashes.IO.print

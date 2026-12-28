// expect: 540
// A handle sits in a function whose parameter the arm's post calls, so the post cannot own its
// captures and is an arena closure that holds a reference to the operation's argument until its
// body has run. Here the handle's value is a list and the post answers one built from the
// argument: an append of a call's result over it, its tail, the argument itself, a cell onto it,
// and a text taken out of it. The post's result must not keep the post's reference alive: a result
// the post owns holds references of its own, and any other result is copied into the arena before
// the reference is given back.
capability Op =
    | op : List(Int) -> Unit

capability TextOp =
    | textOp : List(Str) -> Unit

let tx i = "t" + Ashes.Text.fromInt(i)

let recursive mk i =
    if i < 0
    then mk(-i)
    else [i, i + 1]

let recursive mkTexts i =
    if i < 0
    then mkTexts(-i)
    else [tx(i), tx(i + 1)]

let recursive loop i n acc =
    if i == n
    then acc
    else
        loop(i + 1)(n)(acc + (let m = mk(i)
        in
            let u = Op.op(m)
            in 1))

let recursive textLoop i n acc =
    if i == n
    then acc
    else
        textLoop(i + 1)(n)(acc + (let m = mkTexts(i)
        in
            let u = TextOp.textOp(m)
            in 1))

let runAppend (f: List(Int) -> List(Int)) =
    handle [loop(0)(4)(0)] with
        | Op.op(a) ->
            match resume(Unit) with
                | r ->
                    Ashes.Collection.List.append(f(a))(r)
        | return(r) -> r

let runTail (f: List(Int) -> Int) =
    handle [loop(0)(4)(0)] with
        | Op.op(a) ->
            match resume(Unit) with
                | r ->
                    if f(a) > 0
                    then
                        match a with
                            | [] -> r
                            | _ :: t -> t
                    else r
        | return(r) -> r

let runSelf (f: List(Int) -> Int) =
    handle [loop(0)(4)(0)] with
        | Op.op(a) ->
            match resume(Unit) with
                | r ->
                    if f(a) > 0
                    then a
                    else r
        | return(r) -> r

let runCell (f: List(Int) -> Int) =
    handle [loop(0)(4)(0)] with
        | Op.op(a) ->
            match resume(Unit) with
                | r ->
                    if f(a) > 0
                    then 0 :: a
                    else r
        | return(r) -> r

let runTexts (f: List(Str) -> Int) =
    handle [0
    |> textLoop(0)(4)
    |> tx] with
        | TextOp.textOp(a) ->
            match resume(Unit) with
                | r ->
                    if f(a) > 0
                    then
                        match a with
                            | [] -> r
                            | x :: _ -> x :: r
                    else r
        | return(r) -> r

let recursive textBytes xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> textBytes(rest)(acc + Ashes.Text.byteLength(x))

let recursive total xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + x)

let round i =
    total(runAppend(given (xs) ->
        match xs with
            | [] -> [i]
            | _ :: t -> t))(0) + total(runTail(given (xs) -> Ashes.Collection.List.length(xs) + i - i))(0) + total(runSelf(given (xs) -> Ashes.Collection.List.length(xs) + i - i))(0) + total(runCell(given (xs) -> Ashes.Collection.List.length(xs) + i - i))(0) + textBytes(runTexts(given (xs) -> Ashes.Collection.List.length(xs) + i - i))(0)

let recursive rounds i acc =
    if i == 20
    then acc
    else rounds(i + 1)(acc + round(i))

0
|> rounds(0)
|> Ashes.Text.fromInt
|> Ashes.IO.print

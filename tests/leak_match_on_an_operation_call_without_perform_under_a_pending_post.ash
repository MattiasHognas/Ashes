// expect: 480
// A match directly on an operation call written without the `perform` keyword
// (`match Op.op(x) with | _ -> 1`), in a function running under a handler whose arm leaves a post
// that reads the operation's argument: the perform site adopts the arm's unit result into a counted
// value, which the match's binding owns and releases, as it does behind the keyword. Over 20
// handled rounds of eight performs.
type Box =
    | Box(Str, Int)

capability Op =
    | op : Box -> Unit

let tx i = "t" + Ashes.Text.fromInt(i)

let mk i =
    Box(tx(i))(i)

let step i =
    match i
    |> mk
    |> Op.op with
        | _ -> 1

let recursive loop i n acc =
    if i == n
    then acc
    else loop(i + 1)(n)(acc + step(i) + step(i + 1))

let recursive rounds i acc =
    if i == 20
    then acc
    else
        rounds(i + 1)(acc + (handle loop(0)(4)(0) with
            | Op.op(a) ->
                match resume(Unit) with
                    | r ->
                        match a with
                            | Box(_, k) -> r + k
            | return(r) -> r))

0
|> rounds(0)
|> Ashes.Text.fromInt
|> Ashes.IO.print

// expect: 180
// A handle sits in a function whose parameter the arm's post calls after the resumed work, so the
// post cannot own its captures and is an arena closure; every function that may run while it is
// pending keeps its values in the arena and follows no ownership contract, while a call's result
// is still a counted value the function owns. A join there with one arm answering such a call and
// another an arena value (a literal, a `let`'s cell, the resumed result) is owned by nobody: the
// call's arm stores an arena copy and releases the counted result. Covered as the function's
// result, a `let`'s value, a call's argument and a cell's head, for `if` and `match`, nested, in
// plain functions and in the post itself.
capability Op =
    | op : List(Str) -> Unit

let tx i = "t" + Ashes.Text.fromInt(i)

let txs i = [tx(i), tx(i + 1)]

let pick x = x

let recursive text i =
    if i < 0
    then text(-i)
    else
        if i > 1
        then tx(i)
        else "k"

let recursive list i =
    if i < 0
    then list(-i)
    else
        let s = [i]
        in
            if i > 1
            then Ashes.Collection.List.append(s)(s)
            else s

let recursive matched i =
    if i < 0
    then matched(-i)
    else
        let s = ["a"]
        in
            match i with
                | 0 -> s
                | 1 -> txs(i)
                | _ ->
                    i
                    |> txs
                    |> Ashes.Collection.List.append(s)

let recursive nested i =
    if i < 0
    then nested(-i)
    else
        match i with
            | 0 ->
                if i > 3
                then tx(i)
                else "k"
            | _ ->
                match i with
                    | 1 -> tx(i)
                    | 2 -> "q"
                    | _ -> tx(i) + "x"

let recursive bound i =
    if i < 0
    then bound(-i)
    else
        let s = ["a"]
        in
            let v =
                if i > 1
                then txs(i)
                else s
            in
                Ashes.Collection.List.length(v) + Ashes.Text.length(if i > 2
                then tx(i)
                else "k")

let recursive cell i =
    if i < 0
    then cell(-i)
    else
        [if i > 1
        then tx(i)
        else "k", if i > 2
        then "z"
        else tx(i)]

let recursive loop i n acc =
    if i == n
    then acc
    else
        let a =
            Ashes.Text.length(text(i)) + Ashes.Collection.List.length(list(i))
        in
            let b =
                Ashes.Collection.List.length(matched(i)) + Ashes.Text.length(nested(i))
            in
                let c =
                    bound(i) + Ashes.Collection.List.length(cell(i))
                in
                    let m = txs(i)
                    in
                        let u = Op.op(m)
                        in loop(i + 1)(n)(acc + a + b + c)

let run (f: List(Str) -> Int) =
    handle [0
    |> loop(0)(4)
    |> tx] with
        | Op.op(a) ->
            match resume(Unit) with
                | r ->
                    let joined =
                        if f(a) > 1
                        then Ashes.Collection.List.append(r)(a)
                        else r
                    in
                        match f(joined) with
                            | 0 -> r
                            | 1 -> pick(a)
                            | _ -> joined
        | return(r) -> r

let recursive rounds i acc =
    if i == 20
    then acc
    else
        rounds(i + 1)(acc + Ashes.Collection.List.length(run(given (xs) -> Ashes.Collection.List.length(xs) + i - i)))

0
|> rounds(0)
|> Ashes.Text.fromInt
|> Ashes.IO.print

// expect: t5|t4|t2|t2|t1|a / t4|t3|t1|t1|t0|a / t5|t3|t1|t1|t1|a / t2|t2|t2|t2|t2|a / t2,t3
// A loop's let joins its arena state with a counted value, and the accumulator keeps every earlier state. The value comes from an if branch that binds a call result and returns its tail, from a then branch rebuilding the head, from a match arm whose inner if chooses between a borrowed tail and a let-bound list, from a match under an if on a list bound outside both, and from a let body matching a fresh list handed straight on as the state.
let tx i = "t" + Ashes.Text.fromInt(i)

let ls i = [tx(i), tx(i + 1)]

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(tx(n) :: acc)

let recursive elseTail i n st acc =
    if i == n
    then st :: acc
    else
        let a =
            if i % 3 == 2
            then st
            else
                let x = ls(i)
                in
                    match x with
                        | _ :: r -> r
                        | [] -> []
        in elseTail(i + 1)(n)(a)(st :: acc)

let recursive thenHead i n st acc =
    if i == n
    then st :: acc
    else
        let a =
            if i % 3 != 2
            then
                let x = ls(i)
                in
                    match x with
                        | p :: _ -> [p]
                        | [] -> []
            else st
        in thenHead(i + 1)(n)(a)(st :: acc)

let recursive innerIf i n st acc =
    if i == n
    then st :: acc
    else
        let a =
            if i % 3 == 2
            then st
            else
                match ls(i) with
                    | s :: js ->
                        let x = [s]
                        in
                            if i % 2 == 0
                            then js
                            else x
                    | [] -> st
        in innerIf(i + 1)(n)(a)(st :: acc)

let recursive boundOutside i n st acc =
    if i == n
    then st :: acc
    else
        let a =
            let w = churn(i + 2)([])
            in
                if i % 3 == 2
                then st
                else
                    match w with
                        | _ :: js -> js
                        | [] -> st
        in boundOutside(i + 1)(n)(a)(st :: acc)

let recursive handedOn i n st =
    if i == n
    then st
    else
        handedOn(i + 1)(n)(let w = churn(i + 2)([])
        in
            match w with
                | _ :: js -> js
                | [] -> st)

let hd xs =
    match xs with
        | h :: _ -> h
        | [] -> "-"

let show ys =
    ys
    |> Ashes.Collection.List.map(hd)
    |> Ashes.Text.join("|")

Ashes.IO.print(show(elseTail(0)(5)(["a"])([])) + " / " + show(thenHead(0)(5)(["a"])([])) + " / " + show(innerIf(0)(5)(["a"])([])) + " / " + show(boundOutside(0)(5)(["a"])([])) + " / " + Ashes.Text.join(",")([]
|> churn(1)
|> handedOn(0)(2)))

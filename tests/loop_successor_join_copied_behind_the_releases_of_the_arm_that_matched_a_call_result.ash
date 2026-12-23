// expect: t2|t1|t0|a / t3|t2|t1|t0|a / t4|t2|t2|t1|a / t4|t3|t2|t1|a
// A loop's let joins its arena state with a counted value an arm builds after matching a call result, and the accumulator keeps every earlier state: the arm releases what it matched and bound before it resets its arena windows, and the copy of its value is written behind those resets, so the next round's copy does not land on the state the accumulator still reads. The arm's value is a list rebuilt from a let-bound list, the same beside an arm returning a part of the state, a tail of an Option's payload, and a tail borrowed from the matched call result.
let tx i = "t" + Ashes.Text.fromInt(i)

let ls i = [tx(i), tx(i + 1)]

let pick i =
    if i % 3 == 2
    then None
    else
        i
        |> ls
        |> Some

let recursive rebuilt i n st acc =
    if i == n
    then st :: acc
    else
        let a =
            match ls(i) with
                | s :: js ->
                    let x = [s]
                    in
                        match x with
                            | p :: _ -> [p]
                            | [] -> []
                | [] -> st
        in rebuilt(i + 1)(n)(a)(st :: acc)

let recursive besidePart i n st acc =
    if i == n
    then st :: acc
    else
        let a =
            match ls(i) with
                | s :: js ->
                    let x = [s, s]
                    in
                        match x with
                            | p :: _ -> [p]
                            | [] -> []
                | [] ->
                    match st with
                        | _ :: rest -> rest
                        | [] -> st
        in besidePart(i + 1)(n)(a)(st :: acc)

let recursive payloadTail i n st acc =
    if i == n
    then st :: acc
    else
        let a =
            match pick(i) with
                | Some(v) ->
                    let x = v
                    in
                        match x with
                            | _ :: rest -> rest
                            | [] -> []
                | None -> st
        in payloadTail(i + 1)(n)(a)(st :: acc)

let recursive borrowedTail i n st acc =
    if i == n
    then st :: acc
    else
        let a =
            match ls(i) with
                | s :: js ->
                    let x = [s]
                    in
                        match x with
                            | _ :: _ -> js
                            | [] -> []
                | [] -> st
        in borrowedTail(i + 1)(n)(a)(st :: acc)

let hd xs =
    match xs with
        | h :: _ -> h
        | [] -> "-"

let show ys =
    ys
    |> Ashes.Collection.List.map(hd)
    |> Ashes.Text.join("|")

Ashes.IO.print(show(rebuilt(0)(3)(["a"])([])) + " / " + show(besidePart(0)(4)(["a"])([])) + " / " + show(payloadTail(0)(4)(["a"])([])) + " / " + show(borrowedTail(0)(4)(["a"])([])))

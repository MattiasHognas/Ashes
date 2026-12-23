// expect: b,t6,b,b,t2,b,t0,t900,t901|b,t6,b,b,t2,b,t0,t900,t901|b,t6,b,t3,b,t0,t900,t901|b,t3,b,t2,b,t1,b,t0,t900,t901|1802
// A loop binds a cell over the head matched out of a call's list, a later `let` builds the next
// state over that binding, and the self call passing the later binding stands in a branch
// (`let a = match x with | h :: _ -> h :: st | [] -> st in let b = "b" :: a in if c then
// loop(i + 1)(n)(b) else loop(i + 1)(n)(st)`), with the parameter left in the arena by `let st = st0`.
// The self call passing the later binding was looked for in that binding's body and operands only,
// so the first binding was no successor `let`: its cell borrowed the head, the back edge released
// the list, and a later round read the freed text. The texts are 10 KB so that a freed one does not
// keep its content.
let recursive grow s n =
    if n == 0
    then s
    else grow(s + s)(n - 1)

let pad = grow("0123456789")(10)

let tx i = "t" + Ashes.Text.fromInt(i) + pad

let short s =
    pad
    |> Ashes.Text.split(s)
    |> Ashes.Text.join("")

let mk i =
    if i % 5 == 4
    then []
    else [tx(i), tx(i + 1)]

let recursive inBranches i n st0 =
    (let st = st0
    in
        if i == n
        then st
        else
            match (mk(i), tx(i)) with
                | (x, _) ->
                    let a =
                        match x with
                            | h :: _ -> h :: st
                            | [] -> st
                    in
                        let b = "b" :: a
                        in
                            if i % 2 == 0
                            then inBranches(i + 1)(n)(b)
                            else inBranches(i + 1)(n)(st))

let recursive inArgument i n st0 =
    (let st = st0
    in
        if i == n
        then st
        else
            match (mk(i), tx(i)) with
                | (x, _) ->
                    let a =
                        match x with
                            | h :: _ -> h :: st
                            | [] -> st
                    in
                        let b = "b" :: a
                        in
                            inArgument(i + 1)(n)(if i % 2 == 0
                            then b
                            else st))

let recursive inArms i n st0 =
    (let st = st0
    in
        if i == n
        then st
        else
            match (mk(i), tx(i)) with
                | (x, _) ->
                    let a =
                        match x with
                            | h :: _ -> h :: st
                            | [] -> st
                    in
                        let b = "b" :: a
                        in
                            match i % 3 with
                                | 0 -> inArms(i + 1)(n)(b)
                                | 1 -> inArms(i + 2)(n)(st)
                                | _ -> inArms(i + 1)(n)([tx(i)]))

let recursive direct i n st0 =
    (let st = st0
    in
        if i == n
        then st
        else
            match (mk(i), tx(i)) with
                | (x, _) ->
                    let a =
                        match x with
                            | h :: _ -> h :: st
                            | [] -> st
                    in
                        let b = "b" :: a
                        in direct(i + 1)(n)(b))

let joined xs =
    xs
    |> Ashes.Text.join(",")
    |> short

let r1 =
    900
    |> mk
    |> inBranches(0)(7)
    |> joined

let r2 =
    900
    |> mk
    |> inArgument(0)(7)
    |> joined

let r3 =
    900
    |> mk
    |> inArms(0)(9)
    |> joined

let r4 =
    900
    |> mk
    |> direct(0)(4)
    |> joined

let r5 =
    900
    |> mk
    |> inBranches(0)(2000)
    |> Ashes.Collection.List.length
    |> Ashes.Text.fromInt

Ashes.IO.print(r1 + "|" + r2 + "|" + r3 + "|" + r4 + "|" + r5)

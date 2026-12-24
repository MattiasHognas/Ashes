// expect: 3dove3:dove3,dove4 1dove1: 1dove1: 4087
// The list in the answer of `emptied` is empty at any type; the argument's own list is released.
let named i = "dove" + Ashes.Text.fromInt(i)

let make i = (i, named(i), [named(i), named(i + 1)])

let emptied x =
    match x with
        | (k, s, _) -> (k, s, [])

let show v =
    match v with
        | (k, s, js) -> Ashes.Text.fromInt(k) + s + ":" + Ashes.Text.join(",")(js)

let recursive countdown i st =
    if i == 0
    then st
    else
        let a =
            i
            |> make
            |> emptied
        in countdown(i - 1)(a)

let run (n: Int) =
    match (3
    |> make
    |> countdown(n), 1) with
        | (v, _) -> show(v)

let listed (n: Int) =
    match [3
    |> make
    |> countdown(n)] with
        | v :: _ -> show(v)
        | [] -> ""

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(run(i % 4)) + Ashes.Text.byteLength(listed(i % 3)))

Ashes.IO.print(run(0) + " " + run(1) + " " + listed(3) + " " + Ashes.Text.fromInt(rounds(0)(0)))

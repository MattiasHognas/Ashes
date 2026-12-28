// expect: c1c2c3 y1c1c2c3 y1c1c2 1949 wc1c2c3 1000
// A loop's successor let conses the popped head back onto the consumed tail in the arena: the
// cell borrows the head, owned by the caller's list for the whole call, and the result leaves
// through the boundary copy, so the head keeps no surplus reference.
let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let recursive loop n xs =
    if n == 0
    then xs
    else
        let next =
            match xs with
                | [] -> ["z" + Ashes.Text.fromInt(n)]
                | x :: rest ->
                    if n % 2 == 0
                    then x :: rest
                    else "y" + Ashes.Text.fromInt(n) :: x :: rest
        in loop(n - 1)(next)

let recursive join xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> join(rest)(acc + x)

let shared = churn(3)([])

let other = "w" :: shared

let r0 = loop(0)(shared)

let r1 = loop(1)(shared)

let r2 =
    []
    |> churn(2)
    |> loop(2)

let r3 =
    (let input = churn(2)([])
    in loop(1000)(input))

let junk = churn(1000)([])

Ashes.IO.print(join(r0)("") + " " + join(r1)("") + " " + join(r2)("") + " " + Ashes.Text.fromInt(""
|> join(r3)
|> Ashes.Text.byteLength) + " " + join(other)("") + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))

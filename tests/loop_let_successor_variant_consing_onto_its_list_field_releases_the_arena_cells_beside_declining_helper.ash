// expect: 3:6 4:8 6:11 100003:425938 1000 used!
// A let-bound variant whose list field is the matched list, or one or two arena cons cells built onto it, is the successor: its arena cells release the references they hold. 0, 1, 2 and 100,000 iterations, results read after 1,000 further allocations. Beside a used declining helper.
type Box(a) =
    | Empty
    | Full(a)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let recursive join xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> join(rest)(acc + x)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive loop n last =
    if n == 0
    then last
    else
        let next =
            match last with
                | Empty -> Empty
                | Full(xs) ->
                    if n % 3 == 0
                    then Full(xs)
                    else
                        if n % 3 == 1
                        then Full("e" + Ashes.Text.fromInt(n) :: xs)
                        else Full("a" + Ashes.Text.fromInt(n) :: "b" :: xs)
        in loop(n - 1)(next)

let out k =
    match []
    |> churn(3)
    |> Full
    |> loop(k) with
        | Empty -> "empty"
        | Full(xs) ->
            Ashes.Text.fromInt(Ashes.Collection.List.length(xs)) + ":" + Ashes.Text.fromInt(""
            |> join(xs)
            |> Ashes.Text.byteLength)

let r0 = out(0)

let r1 = out(1)

let r2 = out(2)

let r3 = out(100000)

let junk = churn(1000)([])

Ashes.IO.print(r0 + " " + r1 + " " + r2 + " " + r3 + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)) + " " + usedThunk(0))

// expect: seed0:0 seed1x:0 seed2x:1 litx:50000 1000 used!
// A let-bound variant successor holds a tuple whose string is a literal on some paths, a retained or fresh string on others: the literal is passed by, the others released. 0, 1, 2 and 100,000 iterations, results read after 1,000 further allocations. Beside a used declining helper.
type Box(a) =
    | Empty
    | Full(a)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let show b =
    match b with
        | Empty -> "empty"
        | Full((s, k)) -> s + ":" + Ashes.Text.fromInt(k)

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
                | Empty -> Full(("lit", n))
                | Full((s, k)) ->
                    if n % 2 == 0
                    then Full((s, k + 1))
                    else
                        if n % 3 == 0
                        then Full(("lit", k))
                        else Full((s + "x", k))
        in loop(n - 1)(next)

let out k =
    Full(("seed" + Ashes.Text.fromInt(k), 0))
    |> loop(k)
    |> show

let r0 = out(0)

let r1 = out(1)

let r2 = out(2)

let r3 = out(100000)

let junk = churn(1000)([])

Ashes.IO.print(r0 + " " + r1 + " " + r2 + " " + r3 + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)) + " " + usedThunk(0))

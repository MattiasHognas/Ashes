// expect: seed0:0 seed1:2 seed2:4 t3:91668 1000 used!
// Two chained let-bound tuples, the second rebuilt out of the first and borrowing its string; either is the successor. Only a tuple that owns its string releases it. 0, 1, 2 and 100,000 iterations, results read after 1,000 further allocations. Beside a used declining helper.
let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let show p =
    match p with
        | (s, k) -> s + ":" + Ashes.Text.fromInt(k)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let seed k = ("seed" + Ashes.Text.fromInt(k), 0)

let recursive loop n last =
    if n == 0
    then last
    else
        let next =
            match last with
                | (s, k) ->
                    if n % 3 == 0
                    then ("t" + Ashes.Text.fromInt(n), k)
                    else (s, k + 1)
        in
            let again =
                match next with
                    | (s, k) ->
                        if n % 4 == 0
                        then (s + "+", k)
                        else (s, k + 1)
            in
                if n == 1
                then again
                else
                    if n % 2 == 0
                    then loop(n - 1)(again)
                    else loop(n - 1)(next)

let out k =
    k
    |> seed
    |> loop(k)
    |> show

let r0 = out(0)

let r1 = out(1)

let r2 = out(2)

let r3 = out(100000)

let junk = churn(1000)([])

Ashes.IO.print(r0 + " " + r1 + " " + r2 + " " + r3 + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)) + " " + usedThunk(0))

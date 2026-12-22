// expect: seed0:0 seed1:1 seed2:2 t3:66667 1000 used!
// A let-bound tuple holding a string of the loop parameter (or a fresh one) is the back edge's successor and, on the last iteration, the loop's result; the copy of the dying arena tuple is followed by the release of its string. 0, 1, 2 and 100,000 iterations, results read after 1,000 further allocations. Beside a used declining helper.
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
            if n == 1
            then next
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

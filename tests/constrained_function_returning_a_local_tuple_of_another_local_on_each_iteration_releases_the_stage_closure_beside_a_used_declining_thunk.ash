// expect: used! 1006893 6zq 3893
// A constrained function returns a local function whose tuple result holds another local, which
// captured the string, applied on each of 1,000 iterations: the closure part is copied into the
// arena through its label's twin and the stage closure is released behind each tuple, and a
// tuple kept across the loop and further allocations still runs its closure.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let make (tag: Str) =
    (let local x = (x + x, tag)
    in
        let quadLocal x = (local, x + x)
        in quadLocal)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)(acc + Ashes.Text.byteLength("c" + Ashes.Text.fromInt(n)))

let recursive loop n acc =
    if n == 0
    then acc
    else
        match make("t" + Ashes.Text.fromInt(n))(n) with
            | (f, w) ->
                match f(1) with
                    | (v, t) -> loop(n - 1)(acc + v + w + Ashes.Text.byteLength(t))

let kept = make("z" + "q")(1)

let total = loop(1000)(0)

let churned = churn(1000)(0)

match kept with
    | (f, w) ->
        match f(2) with
            | (v, t) -> Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(total) + " " + Ashes.Text.fromInt(v + w) + t + " " + Ashes.Text.fromInt(churned))

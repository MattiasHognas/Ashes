// expect: used! 1004893 2zq 3893
// A constrained function returns a local function whose tuple result holds the string the local
// captured, applied on each of 1,000 iterations: the local's closure is asked for and released
// behind each tuple, and a tuple kept across the loop and further allocations still reads its
// string.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let make (tag: Str) =
    (let local x = (x + x, tag)
    in local)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)(acc + Ashes.Text.byteLength("c" + Ashes.Text.fromInt(n)))

let recursive loop n acc =
    if n == 0
    then acc
    else
        match make("t" + Ashes.Text.fromInt(n))(n) with
            | (v, t) -> loop(n - 1)(acc + v + Ashes.Text.byteLength(t))

let kept = make("z" + "q")(1)

let total = loop(1000)(0)

let churned = churn(1000)(0)

match kept with
    | (v, t) -> Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(total) + " " + Ashes.Text.fromInt(v) + t + " " + Ashes.Text.fromInt(churned))

// expect: used! 2ssqqqq ssk 2006qzqz 3.5xy 0 11 22 2655580
// A constrained function called at a type its caller leaves open (`let addBoth y = (dbl(y), dbl(x))`
// inside a constrained function, read at Int and at Str): the call through its dictionary took the
// result as an arena value without asking for one, so a string the operator built on the counted heap
// was never released. The call asks for an arena result, as any call of an open type does. Kept
// results are read after 1,000 further allocations; 0, 1, 2 and 100,000 rounds. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let dbl x = x + x

let keep x = x

let run x =
    (let addBoth y = (dbl(y), dbl(x))
    in (addBoth(1), addBoth("s")))

let beside x =
    (let addBoth y = (dbl(y), x)
    in addBoth("s"))

let nested x (n: Int) =
    (let once y =
        y
        |> keep
        |> dbl
    in
        let pair z = (once(z), once(x))
        in pair(n))

let kept = nested("q" + "z")(1003)

let keptRun = run("q")

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        match (n
        |> Ashes.Text.fromInt
        |> run, beside("k")) with
            | (((a, c), (b, d)), (e, f)) -> loop(n - 1)(acc + a + Ashes.Text.byteLength(b + e + f + c + d))

let s = noise(1000)([])

match (keptRun, beside("k"), kept, nested(1.75)(s)) with
    | (((a, c), (b, d)), (e, f), (g, h), (i, j)) ->
        Ashes.IO.print(usedThunk(0) + " " + Ashes.Text.fromInt(a) + b + c + d + " " + e + f + " " + Ashes.Text.fromInt(g) + h + " " + (if j > 3.4
        then "3.5"
        else "low") + (if i == 2000
        then "xy"
        else "no") + " " + Ashes.Text.fromInt(loop(0)(0)) + " " + Ashes.Text.fromInt(loop(1)(0)) + " " + Ashes.Text.fromInt(loop(2)(0)) + " " + Ashes.Text.fromInt(loop(100000)(0)))

// expect: used! 2qqqq 2002qq 0 10 18 900000
// A function literal stored in a tuple beside a value of the enclosing function's type, both over
// the same trait (`let p = (given (y) -> y + y, x + x)`): the literal's operator was given its
// dictionary while the literal's parameter had no type yet, matched neither of the two in scope,
// and the program was rejected as ambiguous. The literal takes its part of the tuple's type first.
// Read after 1,000 further allocations, and in 0, 1, 2 and 100,000 rounds. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let run x =
    (let p =
        (given (y) -> y + y, x + x)
    in
        match p with
            | (f, d) -> (f(1), d))

let two x =
    (let p =
        (given (y) -> y + y, given (z) -> z + z, x)
    in
        match p with
            | (f, g, d) -> (f(1000 + f(1) - 1), g(d)))

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        match (run("q" + Ashes.Text.fromInt(n % 10)), run(n % 2)) with
            | ((a, b), (c, d)) -> loop(n - 1)(acc + a + Ashes.Text.byteLength(b) + c + d)

let kept = run("qq")

let keptTwo = two("q")

let s = noise(1000)([])

match (kept, keptTwo) with
    | ((a, b), (c, d)) ->
        Ashes.IO.print(usedThunk(0) + " " + Ashes.Text.fromInt(a) + b + " " + Ashes.Text.fromInt(c + s - 1000) + d + " " + Ashes.Text.fromInt(loop(0)(0)) + " " + Ashes.Text.fromInt(loop(1)(0)) + " " + Ashes.Text.fromInt(loop(2)(0)) + " " + Ashes.Text.fromInt(loop(100000)(0)))

// expect: used! 34 2q 2 0 112 226 110900000
// A constrained value whose evidence a later use settles, read inside a function lowered again at a
// call's types (`match p with | (f, n) -> f(n)`, `p = (double, 1)`, in a function called with a
// list), was read without its dictionary there, and the caller ran the dictionary's stage as the
// value. Read at a known type and at the function's own type (`(f(1), g(x))`), both reads took
// the function's own dictionary. Each read takes its own, in 0, 1, 2 and 100,000 rounds. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let double x = x + x

let sized xs =
    (let p = (double, 1)
    in
        match p with
            | (f, n) -> (Ashes.Collection.List.length(xs) + f(n), xs))

let beside x =
    (let p =
        (given (y) -> y + y, x)
    in
        match p with
            | (f, d) -> (f(1), d))

let ignoring x =
    (let p =
        (given (y) -> y + y, x)
    in
        match p with
            | (f, d) -> f(1))

let both x (k: Int) =
    (let p = (double, double)
    in
        match p with
            | (f, g) ->
                if k == 0
                then (f(1), g(x))
                else (f(2), x))

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        match (both("q" + Ashes.Text.fromInt(n % 10))(n - 1), both(1.5)(0), both(n % 1000)(0)) with
            | ((a, b), (c, d), (e, f)) ->
                loop(n - 1)(acc + a + Ashes.Text.byteLength(b) + c + (if d > 2.5
                then 100
                else 0) + e + f)

match (sized(["a"]), sized([2, 3]), beside("q")) with
    | ((a, _), (b, _), (c, d)) ->
        Ashes.IO.print(usedThunk(0) + " " + Ashes.Text.fromInt(a * 10 + b) + " " + Ashes.Text.fromInt(c) + d + " " + Ashes.Text.fromInt(ignoring("q")) + " " + Ashes.Text.fromInt(loop(0)(0)) + " " + Ashes.Text.fromInt(loop(1)(0)) + " " + Ashes.Text.fromInt(loop(2)(0)) + " " + Ashes.Text.fromInt(loop(100000)(0)))

// expect: used! 2ss 2ss 2ss 2ss 2ss18 2qq ssqq4 2ss 2 0 26000
// A function constrained over a trait held in a local name inside another constrained binding: a
// tuple of it returned whole (`let p = (double, double) in p`), rebuilt from its parts, returned
// through a call or beside a scalar, a second name for it read at two types, and a nested function
// using an operator at the enclosing function's type. The reads took no dictionary, or the one the
// trait's name alone picked, so the program was rejected, crashed, or called an operator of
// another type. Each read takes the evidence of its own type, also in 0 and 2,000 rounds.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let double x = x + x

let same q = q

let pairOf (k: Int) =
    (let p = (double, double)
    in p)

let swapped (k: Int) =
    (let p = (double, double)
    in
        match p with
            | (f, g) -> (g, f))

let throughCall (k: Int) =
    (let p = (double, double)
    in same(p))

let named =
    (let c = double
    in (c, c))

let mixed x =
    (let c = double
    in (c, c("s"), c(x), c(x + x)))

let nested x =
    (let addBoth y = (y + y, x + x)
    in addBoth)

let beside (k: Int) =
    (let p = (double, 1)
    in p)

let show pair =
    match pair with
        | (f, g) ->
            Ashes.Text.fromInt(f(1)) + g("s")

let showMixed (k: Int) =
    match mixed(k) with
        | (f, s, i, j) ->
            Ashes.Text.fromInt(f(1)) + s + Ashes.Text.fromInt(i + j)

let showNested (k: Int) =
    match (nested("q")(k), nested(2)("s")) with
        | ((a, c), (b, d)) -> (Ashes.Text.fromInt(a) + c, b + "qq" + Ashes.Text.fromInt(d))

let showBeside (k: Int) =
    match beside(k) with
        | (f, n) -> f(k) * n

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        loop(n - 1)(acc + Ashes.Text.byteLength(show(pairOf(n)) + show(swapped(n)) + show(throughCall(n)) + show(named)) + showBeside(1) - 1)

match showNested(1) with
    | (a, b) ->
        Ashes.IO.print(usedThunk(0) + " " + show(pairOf(1)) + " " + show(swapped(1)) + " " + show(throughCall(1)) + " " + show(named) + " " + showMixed(3) + " " + a + " " + b + " " + show(pairOf(2)) + " " + Ashes.Text.fromInt(showBeside(1)) + " " + Ashes.Text.fromInt(loop(0)(0)) + " " + Ashes.Text.fromInt(loop(2000)(0)))

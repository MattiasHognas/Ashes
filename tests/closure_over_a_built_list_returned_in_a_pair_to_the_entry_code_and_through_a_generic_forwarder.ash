// expect: 9 5 | 0 8 17 7500700000 | 3893
// A generic function returns a pair of a closure over its own list and its argument. The entry code
// takes one pair apart and reads it after 1,000 further allocations; a loop takes one apart at every
// iteration through a generic function that only forwards the call (0, 1, 2 and 100,000 times).
let recursive build (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else build(n - 1)("j" + Ashes.Text.fromInt(n) :: acc)

let recursive lengths (xs: List(Str)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> lengths(rest)(acc + Ashes.Text.byteLength(x))

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength("n" + Ashes.Text.fromInt(n)))

let mk (i: Int) (x: a) =
    (let xs = build(i % 5 + 1)([])
    in
        let f =
            given (k: Int) -> lengths(xs)(k)
        in (f, x))

let forward (x: a) = mk(2)(x)

let recursive loop (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        match forward(i) with
            | (f, n) -> loop(i - 1)(acc + f(i) + n - n / 2)

let pair = mk(3)(5)

let churn = noise(1000)(0)

let entry =
    match pair with
        | (f, n) ->
            Ashes.Text.fromInt(f(1)) + " " + Ashes.Text.fromInt(n)

let sums =
    Ashes.Text.fromInt(loop(0)(0)) + " " + Ashes.Text.fromInt(loop(1)(0)) + " " + Ashes.Text.fromInt(loop(2)(0)) + " " + Ashes.Text.fromInt(loop(100000)(0))

Ashes.IO.print(entry + " | " + sums + " | " + Ashes.Text.fromInt(churn))

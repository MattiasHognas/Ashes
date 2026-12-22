// expect: used! t7 same7 t7t7 same7 t7 5 t7!t7 0 7 12679 1000
// A call's string result stored in a returned record beside a stage of a local constrained value:
// the record's string is copied into the arena with the stage, and the counted string the call
// returned stayed live. One string field and two, the same string in both, a plain closure beside
// it, and the string read again after the record is built; 0, 1 and 1,000 calls; read after 1,000
// further allocations.
type Kept =
    | label: Str
    | run: Int -> Str
    | other: Str

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let num (n: Int) = Ashes.Text.fromInt(n)

let make (tag: Str) =
    (let test x =
        given (y) ->
            if x == y
            then "same" + num(7)
            else
                if x < y
                then tag
                else "less" + tag
    in test)

let record (u: Int) =
    (let l = make("t" + num(u))
    in
        let held = l(5)
        in Kept(label = held(6), run = held, other = "o"))

let doubled (u: Int) =
    (let l = make("t" + num(u))
    in
        let held = l(5)
        in
            let s = held(6)
            in Kept(label = s, run = held, other = s))

let plain (u: Int) =
    (let l = make("t" + num(u))
    in
        let held = l(5)
        in
            Kept(label = held(6), run = given (y) -> num(y), other = "o"))

let again (u: Int) =
    (let l = make("t" + num(u))
    in
        let held = l(5)
        in
            let s = held(6)
            in (s + "!", held, s))

let recursive loop (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        let k = record(i)
        in
            let d = doubled(i)
            in loop(i - 1)(acc + Ashes.Text.byteLength(k.label + d.label + d.other) + 1)

let first = record(7)

let second = doubled(7)

let third = plain(7)

let fourth = again(7)

let counts =
    num(loop(0)(0)) + " " + num(loop(1)(0)) + " " + num(loop(1000)(0))

let noise = churn(1000)([])

match fourth with
    | (a, _f, b) ->
        Ashes.IO.print(usedThunk(0) + " " + first.label + " " + first.run(5) + " " + second.label + second.other + " " + second.run(5) + " " + third.label + " " + third.run(5) + " " + a + b + " " + counts + " " + num(Ashes.Collection.List.length(noise)))

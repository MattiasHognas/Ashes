// expect: used! same7 t7 same7 t7 8 t7same7 7same7 0 9 12786 1000
// A stage of a local constrained value (`held = l(5)`) returned in an aggregate: the stage captures
// a value of the constrained type, which only a copier of the concrete type copies, and a field
// beside it computed by calling the stage kept it from being copied at all, so the stage, its
// environment and its captures stayed live. The field may be the very string the stage captured
// (`held(6)`), read here after the stage's owner is released. `Some`, a pair, a tuple with a
// number, a record; 0, 1 and 1,000 calls; read after 1,000 further allocations.
type Kept =
    | run: Int -> Str
    | size: Int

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

let paired (u: Int) =
    (let l = make("t" + num(u))
    in
        let held = l(5)
        in (held(5), Some(held)))

let captured (u: Int) =
    (let l = make("t" + num(u))
    in
        let held = l(5)
        in (held(6), held, held(5), u + 1))

let record (u: Int) =
    (let l = make("t" + num(u))
    in
        let held = l(5)
        in Kept(run = held, size = u))

let recursive loop (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        let k = record(i)
        in
            match captured(i) with
                | (a, _f, b, _n) -> loop(i - 1)(acc + Ashes.Text.byteLength(a + b + k.run(6)))

let first = paired(7)

let second = captured(7)

let third = record(7)

let counts =
    num(loop(0)(0)) + " " + num(loop(1)(0)) + " " + num(loop(1000)(0))

let noise = churn(1000)([])

match (first, second) with
    | ((a, Some(h)), (b, f, c, n)) ->
        Ashes.IO.print(usedThunk(0) + " " + a + " " + h(6) + " " + c + " " + b + " " + num(n) + " " + f(6) + f(5) + " " + num(third.size) + third.run(5) + " " + counts + " " + num(Ashes.Collection.List.length(noise)))
    | _ -> Ashes.IO.print("none")

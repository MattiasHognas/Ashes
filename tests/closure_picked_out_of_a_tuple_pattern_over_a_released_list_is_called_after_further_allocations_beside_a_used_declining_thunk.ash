// expect: used! 1233 1233 2893
// The same beside a used declining helper, called once, its result printed first.
// A curry stage builds an arena closure over a let list; the closure is stored in a tuple
// literal, taken back out by a tuple pattern and returned, and called after 1,000 further
// allocations.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (u: Unit) -> joinAll("")(xs))

let same x = x

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let countOf xs =
    given (u: Unit) ->
        joinAll("")(xs) + Ashes.Text.fromInt(Ashes.Collection.List.length(xs))

let pick (b: Bool) =
    (let xs = build(3)([])
    in
        let p = (countOf(xs), 1)
        in
            match p with
                | (f, _) -> f)

let a = pick(true)

let b = pick(false)

let count = noise(1000)

usedThunk(Unit) + " " + a(Unit) + " " + b(Unit) + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print

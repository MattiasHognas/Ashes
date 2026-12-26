// expect: used! 1233 12331233 2893
// The same beside a used declining helper, called once, its result printed first.
// A curry stage builds an arena closure over a let list; one arm returns it, the other a lambda
// capturing it and a string it computed, and both results are called after 1,000 further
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
        let f = countOf(xs)
        in
            let r = f(Unit)
            in
                if b
                then f
                else
                    given (u: Unit) -> r + f(u))

let a = pick(true)

let b = pick(false)

let count = noise(1000)

usedThunk(Unit) + " " + a(Unit) + " " + b(Unit) + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print

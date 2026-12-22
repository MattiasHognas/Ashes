// expect: used! 0 40zz! 44 40ab1! 88 40ab1! 4788895 40ab1! 1000
// A loop returns its accumulator and its closure parameter in a pair (`then (acc, last)`), the
// closure the applied counted closure of a constrained local function a call made in the previous
// iteration, or the caller's for a loop of no iteration. No owned value is left at the exit, so the
// pair itself is copied onto the counted heap holding the closure, and the caller owns it. Run for
// 0, 1, 2 and 100,000 iterations; the closures are called after 1,000 further allocations.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let make (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "!"
            | [] -> "none"
    in
        let pairUp x = (x + x, tag)
        in
            let keep (h: Int -> (Int, Str)) = h
            in keep(pairUp))

let ap (h: Int -> (Int, Str)) = h(20)

let recursive loop i (acc: Int) (last: Int -> (Int, Str)) =
    if i == 0
    then (acc, last)
    else
        let k = make(["ab" + Ashes.Text.fromInt(i), "cd"])
        in
            match ap(k) with
                | (v, t) -> loop(i - 1)(acc + v + Ashes.Text.byteLength(t))(k)

let run (n: Int) =
    match ["zz", "y"]
    |> make
    |> loop(n)(0) with
        | (total, last) -> (total, last)

let shown (r: (Int, Int -> (Int, Str))) =
    match r with
        | (total, last) ->
            match ap(last) with
                | (v, t) -> Ashes.Text.fromInt(total) + " " + Ashes.Text.fromInt(v) + t

let r0 = run(0)

let r1 = run(1)

let r2 = run(2)

let rn = run(100000)

let noise = churn(1000)([])

usedThunk(Unit) + " " + shown(r0) + " " + shown(r1) + " " + shown(r2) + " " + shown(rn) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) |> Ashes.IO.print

// expect: used! 25001350000 53 15 27 3893
// A function applying its closure parameter to two lists of closures returns the result as a
// reference-counted value of its own (retained or copied at the return, whichever list the
// parameter answered with); a caller copying the list out asks for the whole result, and the
// function hands that reference over instead of leaving it behind the caller's retain. The
// parameter appends the lists or returns the second as it was handed; 0, 1, 2 and 100,000
// calls, two results kept past the loop, and 1,000 allocations before the last read. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive applyAll gs =
    match gs with
        | [] -> 0
        | g :: rest -> g(1) + applyAll(rest)

let recursive plAppend xs ys =
    match xs with
        | [] -> ys
        | h :: t -> h :: plAppend(t)(ys)

let second (_xs: List(Int -> Int)) (ys: List(Int -> Int)) = ys

let adder (n: Int) =
    given (y: Int) -> y + n

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)(acc + Ashes.Text.byteLength("c" + Ashes.Text.fromInt(n)))

let combine (k: List(Int -> Int) -> List(Int -> Int) -> List(Int -> Int)) (n: Int) =
    (let l =
        given (_u) -> [adder(n)]
    in
        let r =
            given (_u) -> [adder(n + 1), adder(n + 2)]
        in
            match (l(0), r(0)) with
                | (a, b) -> k(a)(b))

let recursive loop i acc =
    if i == 0
    then acc
    else
        loop(i - 1)(acc + applyAll(combine(plAppend)(i)) + applyAll(combine(second)(i)))

let kept = combine(second)(5)

let keptAll = combine(plAppend)(7)

let small = loop(0)(0) + loop(1)(0) + loop(2)(0)

let total = loop(100000)(0)

let k = churn(1000)(0)

Ashes.IO.print(usedThunk(0) + " " + Ashes.Text.fromInt(total) + " " + Ashes.Text.fromInt(small) + " " + Ashes.Text.fromInt(applyAll(kept)) + " " + Ashes.Text.fromInt(applyAll(keptAll)) + " " + Ashes.Text.fromInt(k))

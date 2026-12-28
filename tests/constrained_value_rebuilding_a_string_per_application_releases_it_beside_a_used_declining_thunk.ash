// expect: used! 2xx1% 12yy2% 4yy3% 0 11 22 1988900 8ww4% 2893
// A constrained value whose body binds a string its closure captures builds the string again each
// time it is applied to its dictionaries, and the string stayed behind the counted closure the last
// one returned. Applied through a parameter, by name, from a call's result, and partly, with the
// closure kept and applied twice, over 0, 1, 2 and 100,000 rounds and across further allocations. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive sumLen (xs: List(Str)) =
    match xs with
        | [] -> 0
        | h :: r -> Ashes.Text.byteLength(h) + sumLen(r)

let tagOf (n: Int) = Ashes.Text.fromInt(n) + "%"

let makePair (n: Int) =
    (let tag = tagOf(n)
    in
        let two x y = (x + x, y + y, tag)
        in two)

let kept = makePair(1)

let throughParameter f (n: Int) =
    match f(n)("x") with
        | (a, b, t) -> Ashes.Text.fromInt(a) + b + t

let byName (n: Int) =
    match kept(n)("n") with
        | (a, _, t) -> Ashes.Text.fromInt(a) + t

let again f (n: Int) =
    (let g = f(n)
    in
        match g("y") with
            | (a, b, t) ->
                match g("z") with
                    | (c, d, u) -> Ashes.Text.fromInt(a + c) + b + t)

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        loop(n - 1)(acc + Ashes.Text.byteLength(throughParameter(kept)(n)) + Ashes.Text.byteLength(byName(n)) + 3)

let partly = kept(4)

let shown =
    again(makePair(3))(1)

let noise = churn(1000)([])

let last =
    match partly("w") with
        | (a, b, _) -> Ashes.Text.fromInt(a) + b + tagOf(4)

Ashes.IO.print(usedThunk(0) + " " + throughParameter(kept)(1) + " " + again(makePair(2))(3) + " " + shown + " " + Ashes.Text.fromInt(loop(0)(0)) + " " + Ashes.Text.fromInt(loop(1)(0)) + " " + Ashes.Text.fromInt(loop(2)(0)) + " " + Ashes.Text.fromInt(loop(100000)(0)) + " " + last + " " + Ashes.Text.fromInt(sumLen(noise)))

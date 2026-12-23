// expect: 2xx1% 2ww3%3 4yy8 0 8 16 1688900 6vv5% 2893
// Constrained values of three and four type variables whose closures return a tuple of what they
// were given beside a captured string. Such a closure's type, `a -> b -> (c, a, b, Str)`, is no
// dictionary's `a -> a -> a`, so the dictionaries are counted data and the closure over them and the
// string is released with everything it holds. Applied through a parameter and by name, over 0, 1, 2
// and 100,000 rounds, and kept across further allocations.
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive sumLen (xs: List(Str)) =
    match xs with
        | [] -> 0
        | h :: r -> Ashes.Text.byteLength(h) + sumLen(r)

let tagOf (n: Int) = Ashes.Text.fromInt(n) + "%"

let makeThree (n: Int) =
    (let tag = tagOf(n)
    in
        let three x y z = (x + x, y + y, z + z, tag)
        in three)

let makeFour (n: Int) =
    (let tag = tagOf(n)
    in
        let four w x y z = (w + w, x + x, y + y, z + z, tag)
        in four)

let kept = makeThree(1)

let keptFour = makeFour(3)

let useThree f (n: Int) =
    match f(n)("x")(1.5) with
        | (a, b, _, t) -> Ashes.Text.fromInt(a) + b + t

let useFour f (n: Int) =
    match f(n)("w")(2.5)(n) with
        | (a, b, _, d, t) -> Ashes.Text.fromInt(a) + b + t + Ashes.Text.fromInt(d + 1)

let byName (n: Int) =
    match kept(n)("y")(0.5) with
        | (a, b, c, _) ->
            Ashes.Text.fromInt(a) + b + (if c > 0.5
            then "8"
            else "9")

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        loop(n - 1)(acc + Ashes.Text.byteLength(useThree(kept)(n)) + Ashes.Text.byteLength(byName(n)) - 1)

let partly = makeThree(5)(3)

let noise = churn(1000)([])

let last =
    match partly("v")(1.0) with
        | (a, b, _, t) -> Ashes.Text.fromInt(a) + b + t

Ashes.IO.print(useThree(kept)(1) + " " + useFour(keptFour)(1) + " " + byName(2) + " " + Ashes.Text.fromInt(loop(0)(0)) + " " + Ashes.Text.fromInt(loop(1)(0)) + " " + Ashes.Text.fromInt(loop(2)(0)) + " " + Ashes.Text.fromInt(loop(100000)(0)) + " " + last + " " + Ashes.Text.fromInt(sumLen(noise)))

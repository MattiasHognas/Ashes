// expect: used! 42 xyxy 5 2 40ab3 700001 15
// A `let` with a closed function type annotation bound to a trait-constrained function, at top
// level and inside a function that returns it, called directly, passed on, partially applied and
// called in a loop. The binding's scheme is the annotation's, with no constraint, so its value is
// the function applied to its evidence at the annotated types, not the function itself still
// taking its hidden dictionary parameter. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let double x = x + x

let add2 x y = x + y

let h : Int -> Int = double

let g : Str -> Str = double

let k : Int -> Int -> Int = add2

let plain : Int -> Int =
    given (n) -> n + 1

let make (s: Str) =
    (let pairUp x = (x + x, s)
    in
        let p : Int -> (Int, Str) = pairUp
        in p)

let apply (f: Int -> Int) (n: Int) = f(n)

let recursive loop n acc =
    if n == 0
    then acc
    else loop(n - 1)(acc + h(n) % 7 + k(n)(1) % 5 + apply(h)(1))

let kept = make("ab" + Ashes.Text.fromInt(3))

match kept(20) with
    | (v, t) ->
        Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(h(21)) + " " + g("xy") + " " + Ashes.Text.fromInt(k(2)(3)) + " " + Ashes.Text.fromInt(plain(1)) + " " + Ashes.Text.fromInt(v) + t + " " + Ashes.Text.fromInt(loop(100000)(0)) + " " + Ashes.Text.fromInt(apply(k(10))(5)))

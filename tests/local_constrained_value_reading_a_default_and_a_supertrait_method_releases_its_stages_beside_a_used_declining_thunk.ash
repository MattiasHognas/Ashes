// expect: used! t72 samet7p 4t7 b7t7 t72bsamet7p3 4tt7b71samet7 t7samet7lesst7 9t7 1zqz 2t7qt7 2samet7qt7 2samet7qt7 1000
// A constrained local value over Ord reading `==` through Ord's supertrait Eq and `<`, a default
// method calling the instance's `compare`: a default method had no arena twin, so neither had a
// stage capturing it, and every application left the counted stage, its environment and its
// captures live. One and two such dictionaries, a user trait with a supertrait and a default
// method, results of the type variable, a pair and a string; in a loop of 0, 1, 2 and 100,000
// iterations; read after 1,000 further allocations. Beside a used declining thunk.
trait Sized(a) requires {Eq(a)} =
    | size : a -> Int
    | sizeOrZero : a -> a -> Int =
        given (left) ->
            given (right) ->
                if left == right
                then Sized.size(left)
                else 0

implement Sized(Int) =
    | size =
        given (value) -> value + 4

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let num (n: Int) = Ashes.Text.fromInt(n)

let makeMax (tag: Str) =
    (let larger x y =
        if x == y
        then (y, "same" + tag)
        else
            if x < y
            then (y, tag)
            else (x, tag)
    in larger)

let makeTwo (tag: Str) =
    (let both x y a b =
        if x < y
        then
            if a < b
            then (y, b, tag)
            else (y, a, tag)
        else
            if a == b
            then (x, a, "same" + tag)
            else (x, b, tag)
    in both)

let makeNamed (tag: Str) =
    (let test x y =
        if x == y
        then "same" + tag
        else
            if x < y
            then tag
            else "less" + tag
    in test)

let makeSized (tag: Str) =
    (let sized x y = (Sized.sizeOrZero(x)(y), tag)
    in sized)

let ones (u: Int) =
    (let l = makeMax("t" + num(u))
    in
        let f n m =
            match l(n)(m) with
                | (v, t) -> (t, v)
        in (f(1)(2), f("p")("p"), l(4)(3), l("b" + num(u))("a")))

let twos (u: Int) =
    (let l = makeTwo("t" + num(u))
    in
        let f x y a b =
            match l(x)(y)(a)(b) with
                | (v, w, t) -> (t, v, w)
        in (f(1)(2)("a")("b"), f("p")("o")(3)(3), l(4)(3)("s")("t"), l("b" + num(u))("a")(1)(1)))

let names (u: Int) =
    (let l = makeNamed("t" + num(u))
    in
        let f n m = l(n)(m)
        in f(1)(2) + f("p")("p") + l(4)(3))

let sizes (u: Int) =
    (let l = makeSized("t" + num(u))
    in
        let f n m =
            match l(n)(m) with
                | (v, t) -> num(v) + t
        in f(5)(5))

let loops (u: Int) (n: Int) =
    (let l = makeMax("t" + num(u))
    in
        let recursive walk (i: Int) x y acc =
            if i == 0
            then (x, acc)
            else
                match l(x)(y) with
                    | (v, t) -> walk(i - 1)(v)(y)(t)
        in (walk(n)(1)(2)("z"), walk(n)("q")("a")("z")))

let shown (n: Int) =
    match loops(7)(n) with
        | ((a, b), (c, d)) -> num(a) + b + c + d

let first = ones(7)

let second = twos(7)

let rest = names(7) + " " + sizes(7) + " " + shown(0) + " " + shown(1) + " " + shown(2) + " " + shown(100000)

let noise = churn(1000)([])

let one =
    match first with
        | ((a, b), (c, d), (e, f), (g, h)) -> a + num(b) + " " + c + d + " " + num(e) + f + " " + g + h

let two =
    match second with
        | ((a, b, c), (d, e, f), (g, h, i), (j, k, l)) -> a + num(b) + c + d + e + num(f) + " " + num(g) + h + i + j + num(k) + l

Ashes.IO.print(usedThunk(0) + " " + one + " " + two + " " + rest + " " + num(Ashes.Collection.List.length(noise)))

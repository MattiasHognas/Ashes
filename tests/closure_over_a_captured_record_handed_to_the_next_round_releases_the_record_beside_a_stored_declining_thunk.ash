// expect: 2 203 203 502;6 306 302 306;5 705 703 305;5 405 402 305;5 405 305;1117000;403 305;1000;5
// A loop binds a record over its list and hands a closure over the record on to its next round, which
// returns that closure, a number it gives, or a tuple holding it: the record of every round is released.
// 0 to 3 and 100,000 rounds, 1,000 loops of three, and tuples called again after 1,000 further
// allocations. A thunk kept in a list keeps the closures in the arena.

let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedLength =
    match storedThunks with
        | t :: _ ->
            Unit
            |> t
            |> Ashes.Text.byteLength
        | [] -> 0

type Reg =
    | items: List(Str)

type Ctx =
    | reg: Reg
    | depth: Int

let num (n: Int) = Ashes.Text.fromInt(n)

let recursive build (i: Int) (acc: List(Str)) =
    if i <= 0
    then acc
    else build(i - 1)("b" + num(i) :: acc)

let len (xs: List(Str)) = Ashes.Collection.List.length(xs)

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (x: Int) -> x + len(xs))

let size (r: Reg) = len(r.items)

let recursive alone (reg: Reg) (a: Int -> Int) (i: Int) =
    (let ctx = Ctx(reg = reg, depth = i)
    in
        let g =
            given (x: Int) -> x + size(ctx.reg) + ctx.depth
        in
            if i == 0
            then a
            else alone(Reg(items = build(i % 3 + 1)([])))(g)(i - 1))

let recursive number (reg: Reg) (a: Int -> Int) (b: Int -> Int) (i: Int) =
    (let ctx = Ctx(reg = reg, depth = i)
    in
        let g =
            given (x: Int) -> x + size(ctx.reg) + ctx.depth
        in
            if i == 0
            then a(1) * 100 + b(1)
            else number(Reg(items = build(i % 3 + 1)([])))(b)(g)(i - 1))

let recursive pair (reg: Reg) (a: Int -> Int) (b: Int -> Int) (i: Int) =
    (let ctx = Ctx(reg = reg, depth = i)
    in
        let g =
            given (x: Int) -> x + size(ctx.reg) + ctx.depth
        in
            if i == 0
            then (a, b)
            else
                pair(Reg(items = build(i % 3 + 1)([])))(b)(if i % 2 == 0
                then g
                else a)(i - 1))

let recursive own (reg: Reg) (a: Int -> Int) (i: Int) =
    (let ctx = Ctx(reg = reg, depth = i)
    in
        let g =
            given (x: Int) -> x + size(ctx.reg) + ctx.depth
        in
            if i == 0
            then (g, a)
            else own(Reg(items = build(i % 3 + 1)([])))(g)(i - 1))

let start (u: Int) = Reg(items = build(4)([]))

let sum (p: (Int -> Int, Int -> Int)) =
    match p with
        | (f, g) -> f(1) * 100 + g(1)

let line (n: Int) =
    num(alone(start(0))(mk(1))(n)(1)) + " " + num(number(start(0))(mk(1))(mk(2))(n)) + " " + num(n
    |> pair(start(0))(mk(1))(mk(2))
    |> sum) + " " + num(n
    |> own(start(0))(mk(1))
    |> sum)

let recursive repeat (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        repeat(n - 1)(acc + alone(start(0))(mk(1))(3)(1) + number(start(0))(mk(1))(mk(2))(3) + sum(pair(start(0))(mk(1))(mk(2))(3)) + sum(own(start(0))(mk(1))(3)))

let keptPair =
    pair(start(0))(mk(1))(mk(2))(4)

let keptOwn =
    own(start(0))(mk(1))(2)

let long =
    num(alone(start(0))(mk(1))(100000)(1)) + " " + num(number(start(0))(mk(1))(mk(2))(100000)) + " " + num(100000
    |> own(start(0))(mk(1))
    |> sum)

let total = repeat(1000)(0)

let noise =
    []
    |> build(1000)
    |> len

Ashes.IO.print(line(0) + ";" + line(1) + ";" + line(2) + ";" + line(3) + ";" + long + ";" + num(total) + ";" + num(sum(keptPair)) + " " + num(sum(keptOwn)) + ";" + num(noise) + ";" + num(usedLength))

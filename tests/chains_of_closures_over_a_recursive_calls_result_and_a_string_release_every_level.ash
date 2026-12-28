// expect: 0 101 104 107 108 109 200 4100 c0c3%c9% c9% 20 60000 c10%c11%c12%c13%c14%c15% 910 1000
// A recursive function returning a closure over its own call's result and over a string of its own
// builds a chain of closures. Chains of 0 to 4,000 closures, one of them calling a constrained local
// function at each level; the deepest string read through the chain; a chain bound by a let and
// applied twice; 1,000 chains built in a loop; chains kept in a list; read after 1,000 further
// allocations.
let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let num (n: Int) = Ashes.Text.fromInt(n)

let tagOf (xs: List(Str)) =
    match xs with
        | h :: _ -> h + "%"
        | [] -> "none"

let recursive deep (n: Int) =
    if n == 0
    then
        given (x: Int) -> (x, "c0")
    else
        let tag = tagOf(["c" + num(n)])
        in
            let prev = deep(n - 1)
            in
                let pairUp x = (x + 1, tag)
                in
                    let hold =
                        given (u: Int) ->
                            match prev(u) with
                                | (a, _t) -> pairUp(a)
                    in hold

let recursive wide (n: Int) =
    if n == 0
    then
        given (x: Int) -> (x, "c0")
    else
        let tag = tagOf(["c" + num(n)])
        in
            let prev = wide(n - 1)
            in
                let pairUp x = (x + x, tag)
                in
                    let hold =
                        given (u: Int) ->
                            match prev(u) with
                                | (a, t) ->
                                    match pairUp(0) with
                                        | (z, s) ->
                                            if u == n
                                            then (a + z, s)
                                            else (a + z, t)
                    in hold

let depth (n: Int) (from: Int) =
    match deep(n)(from) with
        | (a, _t) -> a

let textAt (n: Int) (level: Int) =
    match wide(n)(level) with
        | (_a, t) -> t

let twice (n: Int) =
    (let f = deep(n)
    in
        match (f(0), f(0)) with
            | ((a, _s), (b, _t)) -> a + b)

let recursive loop (i: Int) (acc: Int) =
    if i == 0
    then acc
    else loop(i - 1)(acc + depth(20)(40))

let recursive build (i: Int) (acc: List(Int -> (Int, Str))) =
    if i == 0
    then acc
    else build(i - 1)(deep(9 + i) :: acc)

let recursive applied (fs: List(Int -> (Int, Str))) (last: Str) =
    match fs with
        | [] -> last
        | f :: rest ->
            match f(0) with
                | (_a, t) -> applied(rest)(last + t)

let texts = textAt(12)(13) + textAt(12)(3) + textAt(12)(9)

let far = textAt(20)(9)

let double = twice(10)

let looped = loop(1000)(0)

let first = depth(4000)(100)

let listed =
    applied(build(6)([]))("")

let many =
    ""
    |> applied(build(200)([]))
    |> Ashes.Text.byteLength

let noise = churn(1000)([])

Ashes.IO.print(num(depth(0)(0)) + " " + num(depth(1)(100)) + " " + num(depth(4)(100)) + " " + num(depth(7)(100)) + " " + num(depth(8)(100)) + " " + num(depth(9)(100)) + " " + num(depth(100)(100)) + " " + num(first) + " " + texts + " " + far + " " + num(double) + " " + num(looped) + " " + listed + " " + num(many) + " " + num(Ashes.Collection.List.length(noise)))

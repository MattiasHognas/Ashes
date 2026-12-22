// expect: a1!a1|b2!b2b2|c3!<c3c3|d4!?d4|e5!3e5|o6!o6x|literal!literal|s7?s7s7s7|282|2000
// A function returns a tuple of a closure capturing its string parameter and the parameter itself:
// both hold arena copies, so the owned parameter is released behind the tuple. One and two
// closures, a nested one, the parameter twice, after a let, a caller that keeps its own string, in
// a loop; read after 1,000 further allocations.
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler-filler-filler" :: acc)

let mk name =
    (given (u: Str) -> name + u, name)

let mkTwice name =
    (given (u: Str) -> name + u, name, name)

let mkTwo name =
    (given (u: Str) -> name + u, given (v: Str) -> v + name, name)

let mkNested name =
    (given (u: Str) ->
        given (v: Str) -> name + u + v, name)

let mkAfterLet name =
    (let n = Ashes.Text.fromInt(3)
    in
        (given (u: Str) -> name + u + n, name))

let mkOther name =
    (given (u: Str) -> name + u, name + "x")

let useKept (s: Str) =
    match mk(s) with
        | (f, n) -> f("?") + n + s

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        match mk("l" + Ashes.Text.fromInt(n)) with
            | (f, name) ->
                loop(n - 1)(acc + Ashes.Text.length(f(name)))

let a = mk("a" + Ashes.Text.fromInt(1))

let b = mkTwice("b" + Ashes.Text.fromInt(2))

let c = mkTwo("c" + Ashes.Text.fromInt(3))

let d = mkNested("d" + Ashes.Text.fromInt(4))

let e = mkAfterLet("e" + Ashes.Text.fromInt(5))

let o = mkOther("o" + Ashes.Text.fromInt(6))

let lit = mk("literal")

let own = "s" + Ashes.Text.fromInt(7)

let kept = useKept(own)

let count = churn(1000)([])

let fromA =
    match a with
        | (f, n) -> f("!") + n

let fromB =
    match b with
        | (f, n, m) -> f("!") + n + m

let fromC =
    match c with
        | (f, g, n) -> f("!") + g("<") + n

let fromD =
    match d with
        | (f, n) -> f("!")("?") + n

let fromE =
    match e with
        | (f, n) -> f("!") + n

let fromO =
    match o with
        | (f, n) -> f("!") + n

let fromLit =
    match lit with
        | (f, n) -> f("!") + n

let more = churn(1000)([])

Ashes.IO.print(fromA + "|" + fromB + "|" + fromC + "|" + fromD + "|" + fromE + "|" + fromO + "|" + fromLit + "|" + kept + own + "|" + Ashes.Text.fromInt(loop(50)(0)) + "|" + Ashes.Text.fromInt(count + more))

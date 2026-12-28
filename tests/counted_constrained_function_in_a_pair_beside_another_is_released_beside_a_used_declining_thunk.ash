// expect: used! 11i1i1 11t7t7 11t7t7 t711 11t70 0 27 30786 1000
// A constrained function that is a counted value of an outer let (`top`, its closure capturing a
// string built at run time) put into a constrained value's literal beside another constrained
// function, so that the literal takes two dictionaries: the element is the closure its evidence
// applied, not that value, yet it took a reference on the value's behalf, and two such elements
// made the tuple a counted one no caller releases. `top` twice, beside a function that is no
// counted value and on either side of it, through a second name, and local ones; 0, 1 and 1,000
// reads; read after 1,000 further allocations. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type Box =
    | Box(Int)

implement BitXor(Box) =
    | bitXor =
        given (left) ->
            given (right) ->
                match (left, right) with
                    | (Box(x), Box(y)) -> Box((x ^ y) + 11)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let cancel : Unit -> a -> a requires {BitXor(a)} =
    given (_marker) ->
        given (value) -> value ^ value

let clear = cancel(Unit)

let open b =
    match b with
        | Box(n) -> Ashes.Text.fromInt(n)

let tagged (tag: Str) =
    (let twice x = (x ^ x, tag)
    in twice)

let top = tagged("t" + Ashes.Text.fromInt(7))

let tops = (top, top)

let kept = tops

let beside = (top, clear)

let between = (clear, top, clear)

let onLocal (u: Int) =
    (let l = tagged("i" + Ashes.Text.fromInt(u))
    in
        let p = (l, clear, l)
        in
            match p with
                | (f, g, h) ->
                    match (f(Box(u)), h(u)) with
                        | ((b, s), (_n, t)) ->
                            open(g(b)) + s + t)

let onTops (u: Int) =
    match tops with
        | (g, h) ->
            match (g(Box(u)), h(u)) with
                | ((b, t), (_c, s)) -> open(b) + t + s

let onKept (u: Int) =
    match kept with
        | (g, h) ->
            match (g(Box(u)), h(u)) with
                | ((b, t), (_c, s)) -> open(b) + t + s

let onBeside (u: Int) =
    match beside with
        | (g, h) ->
            match g(u) with
                | (b, t) ->
                    t + open(h(Box(b)))

let onBetween (u: Int) =
    match between with
        | (f, g, h) ->
            match g(Box(u)) with
                | (b, t) ->
                    open(f(b)) + t + Ashes.Text.fromInt(h(u))

let recursive loop (i: Int) (acc: Int) =
    if i == 0
    then acc
    else loop(i - 1)(acc + Ashes.Text.byteLength(onLocal(i) + onTops(i) + onKept(i) + onBeside(i) + onBetween(i)))

let once = onLocal(1) + " " + onTops(1) + " " + onKept(2) + " " + onBeside(1) + " " + onBetween(1)

let counts =
    Ashes.Text.fromInt(loop(0)(0)) + " " + Ashes.Text.fromInt(loop(1)(0)) + " " + Ashes.Text.fromInt(loop(1000)(0))

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(0) + " " + once + " " + counts + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))

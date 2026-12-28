type Point =
    | x: Int
    | y: Int

let shadowed (s: Str) =
    ((let s = s + "."
    in
        given (u: Str) -> s + u))(s + "!")

let generic k =
    ((let k =
        given (z) -> z
    in
        given (u) -> (k(u), k("t"))))(k(1))

let record (p: Point) =
    ((let p = Point(x = 1, y = 2)
    in
        given (n: Int) -> p.x + n))(p.y)

let named (s: Str) =
    ((let s = s + "?"
    in
        let g =
            given (u) -> u + s
        in g))(s)

let unshadowed (s: Str) =
    ((let t = s + "."
    in
        given (u) -> t + u))(s)

let stages (s: Str) =
    ((given (a) ->
        given (b) -> a + b + s))(s)("b")

let letStages (s: Str) =
    ((let s = s + "."
    in
        given (a) ->
            given (b) -> (a, s, b)))(1)(s)

Ashes.IO.print(shadowed("a") + named("b") + unshadowed("c") + stages("d") + Ashes.Text.fromInt(record(Point(x = 3, y = 4))))

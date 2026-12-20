// expect: 7|1001000
// A function generic over a numeric trait returns a record of scalars, read at top level and in a
// 1,000-iteration loop.
type Point =
    | x: Int
    | y: Int

let point v = Point(x = 1, y = v + v)

let p = point(3)

let recursive loop i acc =
    if i == 0
    then acc
    else
        let q = point(i)
        in loop(i - 1)(acc + q.y)

Ashes.IO.print(Ashes.Text.fromInt(p.x + p.y) + "|" + Ashes.Text.fromInt(loop(1000)(0)))

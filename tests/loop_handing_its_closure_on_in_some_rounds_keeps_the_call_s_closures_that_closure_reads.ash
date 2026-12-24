// expect: 14 18 105 | 13 19 115 | 17 24 153 | 18 24 139 | a a+t2+t1 a+t8+t7+t5+t4+t2+t1
// A loop wraps its closure over a pair with a call's closure in some rounds and hands it on as it
// is, or over one more function, in the others: the closure handed on still reads what the
// rounds before asked the call for. Every third round, the wrapping edge written first, the
// other edge wrapping as well, the first rounds only, and texts that differ every round. The
// functions read a value of the function around them, and two closure types are declined.
let wrapOf (z: Int) =
    (let recursive build (i: Int) (acc: List(Int)) =
        if i <= 0
        then acc
        else build(i - 1)(i :: acc)
    in
        let mk (n: Int) =
            let xs = build(n)([])
            in
                given (x: Int) -> x + Ashes.Collection.List.length(xs) + z - 1
        in
            let both p x =
                match p with
                    | (f, g) -> f(x) + g(x)
            in
                let pair f g = (f, g)
                in
                    let recursive third (i: Int) (f: Int -> Int) =
                        if i <= 0
                        then f
                        else
                            let p =
                                i % 5 + 1
                                |> mk
                                |> pair(f)
                            in
                                if i % 3 == 0
                                then third(i - 1)(f)
                                else
                                    third(i - 1)(given (x: Int) -> both(p)(x) - x)
                    in
                        let recursive wrapFirst (i: Int) (f: Int -> Int) =
                            if i <= 0
                            then f
                            else
                                let p =
                                    i % 5 + 1
                                    |> mk
                                    |> pair(f)
                                in
                                    if i % 4 != 0
                                    then
                                        wrapFirst(i - 1)(given (x: Int) -> both(p)(x) - x)
                                    else wrapFirst(i - 1)(f)
                        in
                            let recursive added (i: Int) (f: Int -> Int) =
                                if i <= 0
                                then f
                                else
                                    let p =
                                        i % 5 + 1
                                        |> mk
                                        |> pair(f)
                                    in
                                        if i % 3 == 0
                                        then
                                            added(i - 1)(given (x: Int) -> f(x) + 3)
                                        else
                                            added(i - 1)(given (x: Int) -> both(p)(x) - x)
                            in
                                let recursive early (i: Int) (f: Int -> Int) =
                                    if i <= 0
                                    then f
                                    else
                                        let p =
                                            i % 5 + 1
                                            |> mk
                                            |> pair(f)
                                        in
                                            if i > 45
                                            then early(i - 1)(f)
                                            else
                                                early(i - 1)(given (x: Int) -> both(p)(x) - x)
                                in
                                    let show loop =
                                        Ashes.Text.fromInt(loop(4)(mk(3))(1)) + " " + Ashes.Text.fromInt(loop(7)(mk(3))(1)) + " " + Ashes.Text.fromInt(loop(50)(mk(3))(1))
                                    in show(third) + " | " + show(wrapFirst) + " | " + show(added) + " | " + show(early))

let textsOf (z: Int) =
    (let adding (i: Int) =
        let t = "t" + Ashes.Text.fromInt(i * z)
        in
            given (s: Str) -> s + "+" + t
    in
        let through p s =
            match p with
                | (f, g) ->
                    s
                    |> f
                    |> g
        in
            let pair f g = (f, g)
            in
                let recursive chain (i: Int) (f: Str -> Str) =
                    if i <= 0
                    then f
                    else
                        let p =
                            i
                            |> adding
                            |> pair(f)
                        in
                            if i % 3 == 0
                            then chain(i - 1)(f)
                            else
                                chain(i - 1)(given (s: Str) -> through(p)(s))
                in
                    let start =
                        given (s: Str) -> s + ""
                    in chain(0)(start)("a") + " " + chain(3)(start)("a") + " " + chain(8)(start)("a"))

Ashes.IO.print(wrapOf(1) + " | " + textsOf(1))

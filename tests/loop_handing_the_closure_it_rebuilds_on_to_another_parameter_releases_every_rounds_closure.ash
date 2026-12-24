// expect: 11t6,122t6t6|11t20,122t20,1233t20t20|125t20t20|125t0|t15t1|15t1125t1
let recursive texts (i: Int) acc =
    if i <= 0
    then acc
    else texts(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll (acc: Str) (xs: List(Str)) =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let mk (n: Int) =
    (let xs = texts(n)([])
    in
        given (k: Int) -> joinAll("")(xs) + Ashes.Text.fromInt(k))

let two (n: Int) =
    (let t = "t" + Ashes.Text.fromInt(n)
    in
        let recursive go (i: Int) (f: Int -> Str) (g: Int -> Str) =
            if i <= 0
            then f(1) + "," + g(2)
            else
                let own = mk(i % 4)
                in
                    go(i - 1)(given (k: Int) -> own(k) + t)(f)
        in
            go(n)(given (k: Int) -> t + Ashes.Text.fromInt(k))(mk(2)) + t)

let three (n: Int) =
    (let t = "t" + Ashes.Text.fromInt(n)
    in
        let recursive go (i: Int) (f: Int -> Str) (g: Int -> Str) (h: Int -> Str) =
            if i <= 0
            then f(1) + "," + g(2) + "," + h(3)
            else
                let own = mk(i % 4)
                in
                    go(i - 1)(given (k: Int) -> own(k) + t)(f)(g)
        in
            go(n)(given (k: Int) -> t + Ashes.Text.fromInt(k))(mk(2))(mk(3)) + t)

let earlier (n: Int) =
    (let t = "t" + Ashes.Text.fromInt(n)
    in
        let recursive go (i: Int) (f: Int -> Str) (g: Int -> Str) =
            if i <= 0
            then g
            else
                let own = mk(i % 4)
                in
                    go(i - 1)(given (k: Int) -> own(k) + t)(f)
        in
            go(n)(given (k: Int) -> t + Ashes.Text.fromInt(k))(mk(2))(5) + t)

let over (n: Int) =
    (let t = "t" + Ashes.Text.fromInt(n)
    in
        let recursive go (i: Int) (f: Int -> Str) (g: Int -> Str) =
            if i <= 0
            then f
            else
                let own = mk(i % 4)
                in
                    go(i - 1)(given (k: Int) -> own(k) + t + g(k))(f)
        in
            go(n)(given (k: Int) -> t + Ashes.Text.fromInt(k))(mk(2))(5) + t)

Ashes.IO.print(two(6) + "|" + three(20) + "|" + earlier(20) + "|" + earlier(0) + "|" + earlier(1) + "|" + over(1))

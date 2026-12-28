// expect: 25t4t4,35t4t4,25u4u4,c45c4|25t3t3,35t3t3,25u3u3,25c3c3|25t2t2,35t2t2,25u2u2,c25c2|t15t1,t15t1,25u1u1,25c1c1|25t0,35t0,u05u0,c05c0|
let mk (n: Int) =
    (let xs = [Ashes.Text.fromInt(n)]
    in
        given (k: Int) ->
            match xs with
                | x :: _ -> x + Ashes.Text.fromInt(k)
                | [] -> "-")

let older (n: Int) =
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

let wrapOf (m: Int) =
    (let made (n: Int) =
        let xs = [Ashes.Text.fromInt(n + m)]
        in
            given (k: Int) ->
                match xs with
                    | x :: _ -> x + Ashes.Text.fromInt(k)
                    | [] -> "-"
    in
        let olderLocal (n: Int) =
            let t = "t" + Ashes.Text.fromInt(n)
            in
                let recursive go (i: Int) (f: Int -> Str) (g: Int -> Str) =
                    if i <= 0
                    then g
                    else
                        let own = made(i % 4)
                        in
                            go(i - 1)(given (k: Int) -> own(k) + t)(f)
                in
                    go(n)(given (k: Int) -> t + Ashes.Text.fromInt(k))(made(2))(5) + t
        in
            let newest (n: Int) =
                let t = "u" + Ashes.Text.fromInt(n)
                in
                    let recursive go (i: Int) (f: Int -> Str) (g: Int -> Str) =
                        if i <= 0
                        then f
                        else
                            let own = made(i % 4)
                            in
                                go(i - 1)(given (k: Int) -> own(k) + t)(f)
                    in
                        go(n)(given (k: Int) -> t + Ashes.Text.fromInt(k))(made(2))(5) + t
            in
                let chosen (n: Int) =
                    let t = "c" + Ashes.Text.fromInt(n)
                    in
                        let recursive go (i: Int) (f: Int -> Str) (g: Int -> Str) =
                            if i <= 0
                            then
                                if n % 2 == 0
                                then f
                                else g
                            else
                                let own = made(i % 4)
                                in
                                    go(i - 1)(f)(given (k: Int) -> own(k) + t)
                        in
                            go(n)(given (k: Int) -> t + Ashes.Text.fromInt(k))(made(2))(5) + t
                in
                    let recursive all (i: Int) (acc: Str) =
                        if i < 0
                        then acc
                        else all(i - 1)(acc + older(i) + "," + olderLocal(i) + "," + newest(i) + "," + chosen(i) + "|")
                    in all(4)(""))

1
|> wrapOf
|> Ashes.IO.print

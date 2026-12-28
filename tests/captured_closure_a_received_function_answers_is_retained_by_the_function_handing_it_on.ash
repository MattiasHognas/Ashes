// expect: word351word352word353word354word75word556word557word88word359word550word995;word281word282word283word284word285word56word447word78word289word440word84;word211word212word333word214word55word336word337word68word219word330word83;word141word142word223word24word145word36word227word58word149word220word62;word71word72word113word74word35word76word117word48word79word110word61;word41
// A function hands on the closure the function it received answered; that one answers a closure it captured,
// which stays its maker's, or one it made for the call.
let tx (i: Int) = "word" + Ashes.Text.fromInt(i)

let mk (i: Int) =
    (let t = tx(i)
    in
        given (x: Int) -> t + Ashes.Text.fromInt(x))

let holding (g: Int -> Str) (l: List(Str)) =
    given (i: Int) ->
        given (u: Int) -> g

let choosing (g: Int -> Str) (h: Int -> Str) =
    given (i: Int) ->
        given (u: Int) ->
            if i > u
            then g
            else h

let making (i: Int) =
    given (u: Int) -> mk(i + u)

let answered (f: Int -> Int -> Int -> Str) (i: Int) = f(i)(3)

let either (f: Int -> Int -> Int -> Str) (i: Int) =
    if i == 2
    then mk(i)
    else f(i)(3)

let between (f: Int -> Int -> Int -> Str) (g: Int -> Int -> Int -> Str) (i: Int) =
    (let a = f(i)(1)
    in
        let b = g(i)(2)
        in
            if i % 2 == 0
            then a
            else b)

let single (f: Int -> Int -> Str) (i: Int) = f(i)

let run (i: Int) =
    (let g = mk(i * 7)
    in
        let h = mk(i * 11)
        in
            let a =
                answered(holding(g)([tx(i)]))(i)
            in
                let b =
                    answered(choosing(g)(h))(i)
                in
                    let c =
                        either(holding(g)([]))(i)
                    in
                        let d =
                            between(holding(g)([tx(i)]))(making)(i)
                        in
                            let e =
                                between(making)(choosing(h)(g))(i)
                            in
                                let s =
                                    single(given (u: Int) -> h)(i)
                                in a(1) + a(2) + b(3) + c(4) + d(5) + e(6) + s(7) + answered(making)(i)(8) + g(9) + h(0))

let recursive rounds (n: Int) (acc: Str) (last: Int -> Str) =
    if n == 0
    then acc + last(1)
    else
        n
        |> answered(if n % 2 == 0
        then holding(last)([tx(n)])
        else making)
        |> rounds(n - 1)(acc + run(n) + last(n) + ";")

99
|> mk
|> rounds(5)("")
|> Ashes.IO.print

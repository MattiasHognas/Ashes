// expect: 4500
external type Cell resource destructor free
external malloc(Int) -> Cell
external free(consume Cell) -> void

let shut cell =
    (let _ = free(cell)
    in 1)

let chosen n = n % 2 == 0

// A second free of one cell stops the program.
let closedBehindOne n =
    (let first = malloc(24)
    in
        let second = malloc(24)
        in
            let cell =
                if chosen(n)
                then first
                else second
            in
                let _ = free(first)
                in
                    let _ = free(cell)
                    in 1)

let closedBehindTheChoice n =
    (let first = malloc(24)
    in
        let second = malloc(24)
        in
            let cell =
                if chosen(n)
                then first
                else second
            in
                let _ = free(cell)
                in
                    let _ = free(first)
                    in 1)

let storedBehindAClose n =
    (let first = malloc(24)
    in
        let second = malloc(24)
        in
            let cell =
                if chosen(n)
                then first
                else second
            in
                let _ = free(first)
                in
                    let pair = (cell, 1)
                    in 1)

let shutTwice n =
    (let first = malloc(24)
    in
        let second = malloc(24)
        in
            let cell =
                if chosen(n)
                then first
                else second
            in
                let one = shut(first)
                in one * shut(cell))

let shutByALiteral n =
    (let first = malloc(24)
    in
        let second = malloc(24)
        in
            let cell =
                if chosen(n)
                then first
                else second
            in
                let one = shut(first)
                in
                    match [given (u: Int) -> shut(cell)] with
                        | close :: _ -> one * close(1)
                        | [] -> 0)

let recursive rounds n count =
    if n == 0
    then count
    else rounds(n - 1)(count + closedBehindOne(n) + closedBehindTheChoice(n) + storedBehindAClose(n) + shutTwice(n) + shutByALiteral(n))

0
|> rounds(900)
|> Ashes.Text.fromInt
|> Ashes.IO.print

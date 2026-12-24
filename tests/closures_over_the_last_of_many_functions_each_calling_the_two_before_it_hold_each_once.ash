// expect: 525500
// 1,000 closures over the last of 23 functions, each calling the two before it and reading a text
// of the function around them. Copying a closure copied the functions it captured with what those
// capture, one reached twice twice: the copies doubled with every second function, 8 GB here.
let run (seed: Int) =
    (let pad = Ashes.Text.fromInt(seed)
    in
        let h0 (x: Int) = x + 1 + Ashes.Text.byteLength(pad)
        in
            let h1 (x: Int) = h0(x) + 1 + Ashes.Text.byteLength(pad)
            in
                let h2 (x: Int) =
                    if x < 0
                    then h1(x)
                    else h0(x + 1) + Ashes.Text.byteLength(pad)
                in
                    let h3 (x: Int) =
                        if x < 0
                        then h2(x)
                        else h1(x + 1) + Ashes.Text.byteLength(pad)
                    in
                        let h4 (x: Int) =
                            if x < 0
                            then h3(x)
                            else h2(x + 1) + Ashes.Text.byteLength(pad)
                        in
                            let h5 (x: Int) =
                                if x < 0
                                then h4(x)
                                else h3(x + 1) + Ashes.Text.byteLength(pad)
                            in
                                let h6 (x: Int) =
                                    if x < 0
                                    then h5(x)
                                    else h4(x + 1) + Ashes.Text.byteLength(pad)
                                in
                                    let h7 (x: Int) =
                                        if x < 0
                                        then h6(x)
                                        else h5(x + 1) + Ashes.Text.byteLength(pad)
                                    in
                                        let h8 (x: Int) =
                                            if x < 0
                                            then h7(x)
                                            else h6(x + 1) + Ashes.Text.byteLength(pad)
                                        in
                                            let h9 (x: Int) =
                                                if x < 0
                                                then h8(x)
                                                else h7(x + 1) + Ashes.Text.byteLength(pad)
                                            in
                                                let h10 (x: Int) =
                                                    if x < 0
                                                    then h9(x)
                                                    else h8(x + 1) + Ashes.Text.byteLength(pad)
                                                in
                                                    let h11 (x: Int) =
                                                        if x < 0
                                                        then h10(x)
                                                        else h9(x + 1) + Ashes.Text.byteLength(pad)
                                                    in
                                                        let h12 (x: Int) =
                                                            if x < 0
                                                            then h11(x)
                                                            else h10(x + 1) + Ashes.Text.byteLength(pad)
                                                        in
                                                            let h13 (x: Int) =
                                                                if x < 0
                                                                then h12(x)
                                                                else h11(x + 1) + Ashes.Text.byteLength(pad)
                                                            in
                                                                let h14 (x: Int) =
                                                                    if x < 0
                                                                    then h13(x)
                                                                    else h12(x + 1) + Ashes.Text.byteLength(pad)
                                                                in
                                                                    let h15 (x: Int) =
                                                                        if x < 0
                                                                        then h14(x)
                                                                        else h13(x + 1) + Ashes.Text.byteLength(pad)
                                                                    in
                                                                        let h16 (x: Int) =
                                                                            if x < 0
                                                                            then h15(x)
                                                                            else h14(x + 1) + Ashes.Text.byteLength(pad)
                                                                        in
                                                                            let h17 (x: Int) =
                                                                                if x < 0
                                                                                then h16(x)
                                                                                else h15(x + 1) + Ashes.Text.byteLength(pad)
                                                                            in
                                                                                let h18 (x: Int) =
                                                                                    if x < 0
                                                                                    then h17(x)
                                                                                    else h16(x + 1) + Ashes.Text.byteLength(pad)
                                                                                in
                                                                                    let h19 (x: Int) =
                                                                                        if x < 0
                                                                                        then h18(x)
                                                                                        else h17(x + 1) + Ashes.Text.byteLength(pad)
                                                                                    in
                                                                                        let h20 (x: Int) =
                                                                                            if x < 0
                                                                                            then h19(x)
                                                                                            else h18(x + 1) + Ashes.Text.byteLength(pad)
                                                                                        in
                                                                                            let h21 (x: Int) =
                                                                                                if x < 0
                                                                                                then h20(x)
                                                                                                else h19(x + 1) + Ashes.Text.byteLength(pad)
                                                                                            in
                                                                                                let h22 (x: Int) =
                                                                                                    if x < 0
                                                                                                    then h21(x)
                                                                                                    else h20(x + 1) + Ashes.Text.byteLength(pad)
                                                                                                in
                                                                                                    let recursive keep (i: Int) (acc: List(Int -> Int)) =
                                                                                                        if i <= 0
                                                                                                        then acc
                                                                                                        else
                                                                                                            keep(i - 1)((given (x: Int) -> h22(x) + i) :: acc)
                                                                                                    in
                                                                                                        let recursive total (fs: List(Int -> Int)) (acc: Int) =
                                                                                                            match fs with
                                                                                                                | [] -> acc
                                                                                                                | f :: rest -> total(rest)(acc + f(seed))
                                                                                                        in
                                                                                                            total(keep(1000)([]))(0))

1
|> run
|> Ashes.Text.fromInt
|> Ashes.IO.print

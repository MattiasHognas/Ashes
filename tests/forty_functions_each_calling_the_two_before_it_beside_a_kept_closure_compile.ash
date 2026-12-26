// expect: 507564
// Whether a captured function has a complete copy of its own was asked again on every path to it:
// compiling a chain of functions, each calling the two before it, took twice as long for every
// second function, minutes for this one.
let run (seed: Int) =
    (let pad = seed + 1
    in
        let h0 (x: Int) = x + 1 + pad
        in
            let h1 (x: Int) = h0(x) + 1 + pad
            in
                let h2 (x: Int) =
                    if x < 0
                    then h1(x)
                    else h0(x + 1) + pad
                in
                    let h3 (x: Int) =
                        if x < 0
                        then h2(x)
                        else h1(x + 1) + pad
                    in
                        let h4 (x: Int) =
                            if x < 0
                            then h3(x)
                            else h2(x + 1) + pad
                        in
                            let h5 (x: Int) =
                                if x < 0
                                then h4(x)
                                else h3(x + 1) + pad
                            in
                                let h6 (x: Int) =
                                    if x < 0
                                    then h5(x)
                                    else h4(x + 1) + pad
                                in
                                    let h7 (x: Int) =
                                        if x < 0
                                        then h6(x)
                                        else h5(x + 1) + pad
                                    in
                                        let h8 (x: Int) =
                                            if x < 0
                                            then h7(x)
                                            else h6(x + 1) + pad
                                        in
                                            let h9 (x: Int) =
                                                if x < 0
                                                then h8(x)
                                                else h7(x + 1) + pad
                                            in
                                                let h10 (x: Int) =
                                                    if x < 0
                                                    then h9(x)
                                                    else h8(x + 1) + pad
                                                in
                                                    let h11 (x: Int) =
                                                        if x < 0
                                                        then h10(x)
                                                        else h9(x + 1) + pad
                                                    in
                                                        let h12 (x: Int) =
                                                            if x < 0
                                                            then h11(x)
                                                            else h10(x + 1) + pad
                                                        in
                                                            let h13 (x: Int) =
                                                                if x < 0
                                                                then h12(x)
                                                                else h11(x + 1) + pad
                                                            in
                                                                let h14 (x: Int) =
                                                                    if x < 0
                                                                    then h13(x)
                                                                    else h12(x + 1) + pad
                                                                in
                                                                    let h15 (x: Int) =
                                                                        if x < 0
                                                                        then h14(x)
                                                                        else h13(x + 1) + pad
                                                                    in
                                                                        let h16 (x: Int) =
                                                                            if x < 0
                                                                            then h15(x)
                                                                            else h14(x + 1) + pad
                                                                        in
                                                                            let h17 (x: Int) =
                                                                                if x < 0
                                                                                then h16(x)
                                                                                else h15(x + 1) + pad
                                                                            in
                                                                                let h18 (x: Int) =
                                                                                    if x < 0
                                                                                    then h17(x)
                                                                                    else h16(x + 1) + pad
                                                                                in
                                                                                    let h19 (x: Int) =
                                                                                        if x < 0
                                                                                        then h18(x)
                                                                                        else h17(x + 1) + pad
                                                                                    in
                                                                                        let h20 (x: Int) =
                                                                                            if x < 0
                                                                                            then h19(x)
                                                                                            else h18(x + 1) + pad
                                                                                        in
                                                                                            let h21 (x: Int) =
                                                                                                if x < 0
                                                                                                then h20(x)
                                                                                                else h19(x + 1) + pad
                                                                                            in
                                                                                                let h22 (x: Int) =
                                                                                                    if x < 0
                                                                                                    then h21(x)
                                                                                                    else h20(x + 1) + pad
                                                                                                in
                                                                                                    let h23 (x: Int) =
                                                                                                        if x < 0
                                                                                                        then h22(x)
                                                                                                        else h21(x + 1) + pad
                                                                                                    in
                                                                                                        let h24 (x: Int) =
                                                                                                            if x < 0
                                                                                                            then h23(x)
                                                                                                            else h22(x + 1) + pad
                                                                                                        in
                                                                                                            let h25 (x: Int) =
                                                                                                                if x < 0
                                                                                                                then h24(x)
                                                                                                                else h23(x + 1) + pad
                                                                                                            in
                                                                                                                let h26 (x: Int) =
                                                                                                                    if x < 0
                                                                                                                    then h25(x)
                                                                                                                    else h24(x + 1) + pad
                                                                                                                in
                                                                                                                    let h27 (x: Int) =
                                                                                                                        if x < 0
                                                                                                                        then h26(x)
                                                                                                                        else h25(x + 1) + pad
                                                                                                                    in
                                                                                                                        let h28 (x: Int) =
                                                                                                                            if x < 0
                                                                                                                            then h27(x)
                                                                                                                            else h26(x + 1) + pad
                                                                                                                        in
                                                                                                                            let h29 (x: Int) =
                                                                                                                                if x < 0
                                                                                                                                then h28(x)
                                                                                                                                else h27(x + 1) + pad
                                                                                                                            in
                                                                                                                                let h30 (x: Int) =
                                                                                                                                    if x < 0
                                                                                                                                    then h29(x)
                                                                                                                                    else h28(x + 1) + pad
                                                                                                                                in
                                                                                                                                    let h31 (x: Int) =
                                                                                                                                        if x < 0
                                                                                                                                        then h30(x)
                                                                                                                                        else h29(x + 1) + pad
                                                                                                                                    in
                                                                                                                                        let h32 (x: Int) =
                                                                                                                                            if x < 0
                                                                                                                                            then h31(x)
                                                                                                                                            else h30(x + 1) + pad
                                                                                                                                        in
                                                                                                                                            let h33 (x: Int) =
                                                                                                                                                if x < 0
                                                                                                                                                then h32(x)
                                                                                                                                                else h31(x + 1) + pad
                                                                                                                                            in
                                                                                                                                                let h34 (x: Int) =
                                                                                                                                                    if x < 0
                                                                                                                                                    then h33(x)
                                                                                                                                                    else h32(x + 1) + pad
                                                                                                                                                in
                                                                                                                                                    let h35 (x: Int) =
                                                                                                                                                        if x < 0
                                                                                                                                                        then h34(x)
                                                                                                                                                        else h33(x + 1) + pad
                                                                                                                                                    in
                                                                                                                                                        let h36 (x: Int) =
                                                                                                                                                            if x < 0
                                                                                                                                                            then h35(x)
                                                                                                                                                            else h34(x + 1) + pad
                                                                                                                                                        in
                                                                                                                                                            let h37 (x: Int) =
                                                                                                                                                                if x < 0
                                                                                                                                                                then h36(x)
                                                                                                                                                                else h35(x + 1) + pad
                                                                                                                                                            in
                                                                                                                                                                let h38 (x: Int) =
                                                                                                                                                                    if x < 0
                                                                                                                                                                    then h37(x)
                                                                                                                                                                    else h36(x + 1) + pad
                                                                                                                                                                in
                                                                                                                                                                    let h39 (x: Int) =
                                                                                                                                                                        if x < 0
                                                                                                                                                                        then h38(x)
                                                                                                                                                                        else h37(x + 1) + pad
                                                                                                                                                                    in
                                                                                                                                                                        let h40 (x: Int) =
                                                                                                                                                                            if x < 0
                                                                                                                                                                            then h39(x)
                                                                                                                                                                            else h38(x + 1) + pad
                                                                                                                                                                        in
                                                                                                                                                                            let recursive keep (i: Int) (acc: List(Int -> Int)) =
                                                                                                                                                                                if i <= 0
                                                                                                                                                                                then acc
                                                                                                                                                                                else
                                                                                                                                                                                    keep(i - 1)((given (x: Int) -> h1(x) + i) :: acc)
                                                                                                                                                                            in
                                                                                                                                                                                let recursive total (fs: List(Int -> Int)) (acc: Int) =
                                                                                                                                                                                    match fs with
                                                                                                                                                                                        | [] -> acc
                                                                                                                                                                                        | f :: rest -> total(rest)(acc + f(seed))
                                                                                                                                                                                in
                                                                                                                                                                                    seed
                                                                                                                                                                                    |> h40
                                                                                                                                                                                    |> total(keep(1000)([])))

1
|> run
|> Ashes.Text.fromInt
|> Ashes.IO.print
